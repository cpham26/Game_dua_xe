"""Build / render the complete environment proposal WITHOUT importing it into Unity.

Example:
  blender -b -t 6 --python Tools/Blender/build_aurora_realism_review.py -- --phase build
  blender -b Art/AuroraIsland/Realism-Review/Aurora-Environment-Review.blend \
    --python Tools/Blender/build_aurora_realism_review.py -- --phase render --pilot
"""
import argparse
import hashlib
import json
import math
from pathlib import Path
import random
import sys
import time

import bpy
from mathutils import Vector
from bpy_extras.object_utils import world_to_camera_view

TOOLS = Path(__file__).resolve().parent
ROOT = TOOLS.parents[1]
OUT = ROOT / 'Art/AuroraIsland/Realism-Review'
sys.dont_write_bytecode = True
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
sys.path.insert(0, str(TOOLS))

from aurora_geometry import MeshBuffer, build_palette
from aurora_realism_materials import enhance_palette
from aurora_realism_geometry import RealBuffer, palm, pine, shade_tree, bench as realistic_bench


def args():
    p = argparse.ArgumentParser()
    p.add_argument('--phase', choices=('build', 'revise', 'render'), default='build')
    p.add_argument('--pilot', action='store_true')
    p.add_argument('--only', default='')
    p.add_argument('--views', default='front,rear')
    p.add_argument('--samples', type=int, default=48)
    p.add_argument('--width', type=int, default=1200)
    p.add_argument('--force', action='store_true')
    p.add_argument('--hero', action='store_true')
    return p.parse_args(sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else [])


def production_hashes():
    paths = list((ROOT / 'Assets/05_DiaHinh').rglob('*'))
    paths += list((ROOT / 'Assets/02_MaNguon/DiaHinh').rglob('*.cs'))
    paths += list((ROOT / 'Assets/01_Canh').glob('*.unity'))
    return {str(p.relative_to(ROOT)).replace('\\', '/'): hashlib.sha256(p.read_bytes()).hexdigest()
            for p in paths if p.is_file()}


def definitions():
    import aurora_shops as shops
    import aurora_landmarks as landmarks
    import aurora_parks_mountain as parks
    import build_aurora_civic as civic
    import build_aurora_west_district as west
    import build_aurora_rally_props as rally
    import build_aurora_parks_mountain as parks_build
    from build_aurora_kit import BUILDINGS, PROPS

    font = shops.load_vietnamese_font()
    civic.face = font
    palette = shops.extend_palette(build_palette())
    palette.update(parks_build.build_extended_palette())
    palette.update(west.build_west_palette())
    palette.update(rally.build_rally_palette())
    import build_aurora_airport as airport
    from aurora_geometry import material
    for key, spec in airport.SPECS.items():
        palette[key] = material('ReviewAirport_' + key, *spec)
    palette['pine_trunk'] = material('Vỏ thông ba lá', '594535', .92)
    palette['coconut_trunk'] = material('Vỏ dừa ven biển', '84715A', .86)

    # Replace closed foliage blobs with actual leaves throughout the park kit.
    def foliage(mesh, center, radii, mat, seed=0, sides=11, rings=6, lump=.14):
        mesh.leafy_cluster(center, radii, density=450)
    parks.foliage_puff = foliage

    rows = []
    def put(key, name, group, draw, architectural=True):
        rows.append((key, name, group, draw, architectural))
    for key, name, draw in BUILDINGS:
        put(key, name, 'Nhà phố & cửa hàng' if key != 'Pit_Garage' else 'Trường đua', draw)
    for key, name, draw in PROPS:
        if key == 'Rally_Marker':
            continue  # No longer used by the current game.
        if key == 'Palm':
            draw = palm
        if key == 'Pine':
            draw = pine
        if key == 'Bench':
            draw = realistic_bench
        put(key, name, 'Cây xanh' if key in ('Palm', 'Pine') else 'Hạ tầng & tiện ích', draw, False)
    for key, name, _, draw in shops.SHOPS_AND_RESIDENCES:
        put(key, name, 'Nhà ở' if key.startswith('Residence') else 'Nhà phố & cửa hàng', lambda m, f=draw: f(m, font))
    for key, name, _, draw in landmarks.LANDMARKS:
        put(key, name, 'Trường đua' if key.startswith('Race') else 'Công trình đô thị', lambda m, f=draw: f(m, font))
    for key, name, _, draw in parks.ASSETS:
        if key == 'Park_Shade_Tree':
            put(key, name, 'Cây xanh', shade_tree, False)
        else:
            put(key, name, 'Đèo núi' if key.startswith('Mountain') else 'Công viên', lambda m, f=draw: f(m, font), key in ('Park_Kiosk', 'Mountain_Overlook_Lodge'))
    for key, name, draw in (
        ('Island_School', 'Trường THCS Hải Vân', civic.school),
        ('Island_Hospital', 'Bệnh viện đảo Aurora', civic.hospital),
        ('Fire_Station', 'Trạm cứu hỏa', civic.fire_station),
        ('Bay_Library', 'Thư viện ven vịnh', civic.library),
    ):
        put(key, name, 'Công trình công cộng', draw)
    for key, name, draw in (
        ('West_Stadium', 'Sân vận động Tây Vịnh', west.stadium),
        ('West_Sports_Arena', 'Nhà thi đấu đa năng', west.arena),
        ('West_Aquatic_Centre', 'Trung tâm thể thao dưới nước', west.aquatics),
        ('West_Flagpole', 'Cột cờ khu thể thao', west.west_flagpole),
        ('West_Banner_Totem', 'Trụ chỉ dẫn khu thể thao', west.west_banner_totem),
    ):
        put(key, name, 'Khu thể thao', draw)
    put('Rally_Start_Arch', 'Cổng Đèo đất Rừng Thông', 'Đèo núi', lambda m: rally.rally_start_arch(m, font), False)
    return rows, enhance_palette(palette)


def bounds(objects):
    points = [o.matrix_world @ v.co for o in objects if o.type == 'MESH' for v in o.data.vertices]
    return ([min(p[a] for p in points) for a in range(3)], [max(p[a] for p in points) for a in range(3)])


def metrics(objects):
    triangles = vertices = degenerate = invalid = 0
    for obj in objects:
        if obj.type != 'MESH':
            continue
        mesh = obj.data
        if mesh.validate(verbose=False):
            invalid += 1
        mesh.calc_loop_triangles()
        triangles += len(mesh.loop_triangles)
        vertices += len(mesh.vertices)
        degenerate += sum(p.area < 1e-10 for p in mesh.polygons)
        if not all(math.isfinite(c) for v in mesh.vertices for c in v.co):
            raise ValueError('Nonfinite vertices: ' + obj.name)
    low, high = bounds(objects)
    return dict(vertices=vertices, triangles=triangles, degenerate_faces=degenerate, repaired_meshes=invalid,
                bounds_min=low, bounds_max=high, dimensions_m=[round(b - a, 3) for a, b in zip(low, high)])


def build():
    OUT.mkdir(parents=True, exist_ok=True)
    before = production_hashes()
    (OUT / 'Production-Before-SHA256.json').write_text(json.dumps(before, indent=2), 'utf-8')
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.preferences.filepaths.save_version = 0
    source = bpy.context.scene
    source.name = '00 · THƯ VIỆN MẪU CHỜ DUYỆT'
    source.unit_settings.system = 'METRIC'
    rows, palette = definitions()
    catalog = []
    for key, label, group, builder, architectural in rows:
        col = bpy.data.collections.new(key)
        source.collection.children.link(col)
        buffer = RealBuffer(palette, key, architectural)
        builder(buffer)
        obj = buffer.finish(key + ' · Realism', col)
        row = dict(id=key, name=label, group=group, collection=col.name, **metrics([obj]),
                   true_window_openings=buffer.openings, individual_roof_tiles=buffer.tile_count,
                   individual_leaves=buffer.leaf_count, status='awaiting_user_approval')
        catalog.append(row)
        print('BUILT', key, row['triangles'], 'triangles', 'openings', buffer.openings, flush=True)

    import aurora_airport as airport_geo
    airport_geo.PALETTE = palette
    airport_geo.MeshBuffer = lambda p: RealBuffer(p, 'Airport', True)
    for key, label, builder in (
        ('Airport_Runway', 'Đường băng sân bay', airport_geo.runway),
        ('Airport_Apron', 'Sân đỗ máy bay', airport_geo.apron),
        ('Airport_Terminal', 'Nhà ga sân bay Aurora', airport_geo.terminal),
        ('Airport_Tower', 'Tháp không lưu', airport_geo.tower),
        ('Airport_Hangar', 'Nhà chứa máy bay', airport_geo.hangar),
        ('Airport_Service', 'Khu dịch vụ sân bay', airport_geo.service),
        ('Airport_Facilities', 'Hạ tầng đường băng', airport_geo.facilities),
    ):
        col = bpy.data.collections.new(key)
        source.collection.children.link(col)
        objects = builder(col)
        row = dict(id=key, name=label, group='Sân bay', collection=col.name, **metrics(objects),
                   status='awaiting_user_approval',
                   true_window_openings=sum(o.get('real_openings', 0) for o in objects))
        catalog.append(row)
        print('BUILT', key, row['triangles'], flush=True)

    # The source library keeps origin and scale intact; collections are instanced
    # only in separate preview scenes. No exporter or Unity editor is invoked.
    bpy.ops.file.pack_all()
    source['approval_only'] = True
    source['not_installed_in_game'] = True
    bpy.ops.wm.save_as_mainfile(filepath=str(OUT / 'Aurora-Environment-Review.blend'))
    after = production_hashes()
    if before != after:
        raise RuntimeError('Production files changed during art generation')
    (OUT / 'Catalog.json').write_text(json.dumps(catalog, ensure_ascii=False, indent=2), 'utf-8')
    (OUT / 'Build-Validation.json').write_text(json.dumps({
        'model_count': len(catalog), 'production_files_unchanged': before == after,
        'production_file_count': len(before), 'models': catalog,
        'installed_in_game': False,
    }, ensure_ascii=False, indent=2), 'utf-8')
    print('BUILD_COMPLETE', len(catalog), flush=True)


def revise(options):
    bpy.ops.wm.open_mainfile(filepath=str(OUT / 'Aurora-Environment-Review.blend'))
    bpy.context.preferences.filepaths.save_version = 0
    old_materials = {m: m.get('aurora_key', m.name[5:]) for m in bpy.data.materials if m.name.startswith('AR · ')}
    rows, palette = definitions()
    for obj in bpy.data.objects:
        if obj.type == 'MESH':
            for slot in obj.material_slots:
                if slot.material in old_materials:
                    slot.material = palette[old_materials[slot.material]]
    for mat in old_materials:
        if mat.users == 0:
            bpy.data.materials.remove(mat)
    selected = set(options.only.split(',')) if options.only else {'Pine', 'Palm', 'Bench'}
    catalog = json.loads((OUT / 'Catalog.json').read_text('utf-8'))
    for key, name, group, builder, architectural in rows:
        if key not in selected:
            continue
        col = bpy.data.collections[key]
        for obj in list(col.objects):
            bpy.data.objects.remove(obj, do_unlink=True)
        buffer = RealBuffer(palette, key, architectural)
        builder(buffer)
        obj = buffer.finish(key + ' · Realism', col)
        row = next(r for r in catalog if r['id'] == key)
        row.update(metrics([obj]), true_window_openings=buffer.openings,
                   individual_roof_tiles=buffer.tile_count, individual_leaves=buffer.leaf_count)
    bpy.ops.file.pack_all()
    bpy.ops.wm.save_as_mainfile(filepath=str(OUT / 'Aurora-Environment-Review.blend'))
    (OUT / 'Catalog.json').write_text(json.dumps(catalog, ensure_ascii=False, indent=2), 'utf-8')
    print('REVISION_COMPLETE', flush=True)


def camera(scene, position, target, lens=48, ortho=None):
    data = bpy.data.cameras.new('Review camera')
    obj = bpy.data.objects.new('Review camera', data)
    scene.collection.objects.link(obj)
    obj.location = position
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat('-Z', 'Y').to_euler()
    data.lens = lens
    data.clip_end = 15000
    data.clip_start = .03
    if ortho:
        data.type, data.ortho_scale = 'ORTHO', ortho
    scene.camera = obj
    return obj


def setup_scene(name, samples, width, ratio=1.333):
    scene = bpy.data.scenes.new(name)
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = samples
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 8
    scene.cycles.transmission_bounces = 6
    scene.cycles.transparent_max_bounces = 6
    scene.render.resolution_x = width
    scene.render.resolution_y = int(width / ratio)
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGB'
    scene.view_settings.view_transform = 'AgX'
    scene.view_settings.look = 'AgX - Medium High Contrast'
    scene.view_settings.exposure = .55
    scene.render.film_transparent = False
    world = bpy.data.worlds.get('AR · Coastal daylight')
    if world is None:
        world = bpy.data.worlds.new('AR · Coastal daylight')
        world.use_nodes = True
        nodes, links = world.node_tree.nodes, world.node_tree.links
        sky = nodes.new('ShaderNodeTexEnvironment')
        sky.image = bpy.data.images.load(str(OUT / 'Textures/lighting/coastal-sky.hdr'), check_existing=True)
        nodes.get('Background').inputs['Strength'].default_value = .6
        links.new(sky.outputs['Color'], nodes.get('Background').inputs[0])
    scene.world = world
    sun_data = bpy.data.lights.new('AR · Sun', 'SUN')
    sun_data.energy = 2.2
    sun_data.angle = math.radians(2.0)
    sun = bpy.data.objects.new('AR · Sun', sun_data)
    scene.collection.objects.link(sun)
    sun.rotation_euler = (math.radians(26), math.radians(-30), math.radians(145))
    scene.render.use_persistent_data = True
    return scene


def instance(scene, key, position=(0, 0, 0), yaw=0, scale=1):
    obj = bpy.data.objects.new(key + ' · Display', None)
    obj.instance_type = 'COLLECTION'
    obj.instance_collection = bpy.data.collections[key]
    scene.collection.objects.link(obj)
    obj.location = position
    obj.rotation_euler.z = math.radians(yaw)
    obj.scale = (scale,) * 3
    return obj


def ground(scene, palette, size, kind='pavement', center=(0, 0)):
    mesh = MeshBuffer(palette)
    mesh.box((center[0], center[1], -.13), (size, size, .24), kind, .04)
    mesh.finish('Preview ground', scene.collection)


def render_image(scene, path):
    scene.render.filepath = str(path)
    t = time.time()
    bpy.ops.render.render(write_still=True, scene=scene.name)
    print('IMAGE_READY', path.name, 'seconds', round(time.time() - t, 1), flush=True)


def delete_scene(scene):
    objects = list(scene.objects)
    bpy.data.scenes.remove(scene)
    for obj in objects:
        if obj.users == 0:
            bpy.data.objects.remove(obj)


def source_palette():
    palette = {m.get('aurora_key', m.name[5:]): m for m in bpy.data.materials if m.name.startswith('AR · ')}
    palette.setdefault('asphalt', palette['Asphalt'])
    palette.setdefault('grass', palette['Grass'])
    return palette


def solo(row, options, view):
    key = row['id']
    low, high = Vector(row['bounds_min']), Vector(row['bounds_max'])
    size = high - low
    center = (low + high) / 2
    # Airport facilities are distributed along an entire runway. The object
    # photos still show the complete assembly, with close-ups in the hero set.
    large = max(size.x, size.y) > 350
    scene = setup_scene(key + ' · ' + view, options.samples, options.width)
    palette = source_palette()
    instance(scene, key)
    ground(scene, palette, max(size.x, size.y, size.z, 3) * 18, 'cement', (center.x, center.y))
    if view == 'front':
        direction = Vector((.9, -1.4, .65 if size.z < 7 else .56)).normalized()
    elif view == 'rear':
        direction = Vector((-1.0, 1.35, .75)).normalized()
    elif view == 'detail':
        direction = Vector((.5, -1.6, .25)).normalized()
    else:
        direction = Vector((0, -1.4, .9)).normalized()
    if key.startswith('Airport_') and key in ('Airport_Terminal', 'Airport_Hangar', 'Airport_Service'):
        direction = Vector((-1.2, -.9 if view == 'front' else .9, .65)).normalized()
    span = max(size.x * .9, size.y * .8, size.z * 1.25, 1.3)
    distance = span * 2.0
    target = center.copy()
    target.z -= size.z * .03
    if large:
        direction = Vector((.50, -1.0, .85)).normalized()
    shot_camera = camera(scene, target + direction * distance, target, lens=48)
    corners = [Vector((x, y, z)) for x in (low.x, high.x) for y in (low.y, high.y) for z in (low.z, high.z)]
    # Keep a conservative margin around every model, including its rear corners.
    for _ in range(12):
        scene.view_layers[0].update()
        projected = [world_to_camera_view(scene, shot_camera, c) for c in corners]
        if all(.055 < p.x < .945 and .055 < p.y < .945 and p.z > 0 for p in projected):
            break
        distance *= 1.08
        shot_camera.location = target + direction * distance
    framing = {'id': key, 'view': view, 'all_bbox_corners_in_frame':
               all(.025 < p.x < .975 and .025 < p.y < .975 and p.z > 0 for p in projected),
               'projected_bounds': [min(p.x for p in projected), min(p.y for p in projected),
                                    max(p.x for p in projected), max(p.y for p in projected)]}
    (OUT / 'Framing').mkdir(exist_ok=True)
    (OUT / 'Framing' / (key + '-' + view + '.json')).write_text(json.dumps(framing, indent=2), 'utf-8')
    path = OUT / 'Images' / (key + '-' + view + '.png')
    render_image(scene, path)
    delete_scene(scene)


def hero_scenes(options):
    palette = source_palette()
    images = []
    def finish(scene, filename):
        path = OUT / 'Images' / filename
        render_image(scene, path)
        images.append(filename)
        delete_scene(scene)

    scene = setup_scene('Phố ven vịnh · Góc người đi bộ', max(72, options.samples), 1800, 1.6)
    ground(scene, palette, 180, 'asphalt', (0, 4))
    env = RealBuffer(palette, 'street-stage', False)
    env.box((0, -1.1, .06), (62, 4.2, .14), 'pavement')
    for i in range(94):
        env.box((-31 + i * .66, -3.21, .05), (.645, .16, .22), 'sandstone')
    for i in range(13):
        env.box((-30 + i * 5, -7.5, .004), (2.4, .10, .012), 'white')
    env.finish('Vỉa hè và bó vỉa', scene.collection)
    keys = ['Shop_Bookstore', 'Shop_Bakery', 'Shop_Gelato_Tea', 'Shop_Florist_Studio', 'Townhouse_Teal']
    x = -24
    for key in keys:
        col = bpy.data.collections[key]
        lo, hi = bounds(list(col.objects))
        width = hi[0] - lo[0]
        instance(scene, key, (x + width / 2, -lo[1] + 1, .14))
        x += width + .15
    for x in (-25, -6, 14):
        instance(scene, 'Palm', (x, -1.6, .14), yaw=x * 8)
    for x in (-15, 5, 22):
        instance(scene, 'Street_Lamp', (x, -2.5, .14))
        instance(scene, 'Bench', (x + 1.5, -.8, .14), yaw=0)
    camera(scene, (28, -36, 3), (-2, 4, 4.5), lens=40)
    finish(scene, '00-Pho-ven-vinh.png')

    scene = setup_scene('Vườn Aurora · Vật liệu và cây xanh', max(72, options.samples), 1800, 1.6)
    ground(scene, palette, 120, 'grass')
    env = RealBuffer(palette, 'garden-stage', False)
    env.box((0, -3, .015), (45, 4.6, .04), 'pavement')
    env.box((-4, 3.6, .02), (11, 13, .05), 'pavement_alt')
    env.finish('Lối dạo lát đá', scene.collection)
    instance(scene, 'Park_Fountain', (-3, 3, .05))
    instance(scene, 'Park_Gazebo', (9, 8, 0))
    instance(scene, 'Park_Pergola', (-12, 8, 0), yaw=0)
    for key, p in [('Park_Shade_Tree', (0, 14, 0)), ('Palm', (-12, -1, 0)), ('Pine', (18, 15, 0)), ('Park_Flowerbed', (6, -.7, .04)), ('Bench', (2, -1, .04))]:
        instance(scene, key, p)
    camera(scene, (24, -31, 10), (0, 5, 3), lens=42)
    finish(scene, '01-Cong-vien-va-cay.png')

    scene = setup_scene('Nhà ở · Chiều sâu mặt đứng', max(72, options.samples), 1800, 1.6)
    ground(scene, palette, 160)
    for key, x in [('Residence_Limestone_Villa', -15), ('Residence_Terracotta_Row', -6), ('Residence_Modern_Loft', 4), ('Residence_Corner_Midrise', 18)]:
        instance(scene, key, (x, 4, 0))
    for x in (-21, 0, 29):
        instance(scene, 'Palm', (x, -2.8, 0), yaw=x * 13)
    camera(scene, (39, -48, 15), (2, 3, 7), lens=47)
    finish(scene, '02-Nha-o-ven-bien.png')

    scene = setup_scene('Đèo Rừng Thông', max(72, options.samples), 1800, 1.6)
    ground(scene, palette, 150, 'dirt')
    instance(scene, 'Mountain_Overlook_Lodge', (0, 6, 0))
    instance(scene, 'Mountain_Rock_Cluster', (-15, 5, -.01))
    instance(scene, 'Mountain_Viewing_Deck', (17, 5, 0))
    for x, y in [(-18, 12), (-11, 17), (-5, 21), (7, 23), (18, 14), (26, 16)]:
        instance(scene, 'Pine', (x, y, 0), yaw=x * 13, scale=1.1 + (x % 4) * .08)
    camera(scene, (29, -33, 12), (1, 7, 3), lens=42)
    finish(scene, '03-Deo-rung-thong.png')

    # Eye-level material detail avoids relying solely on flattering wide shots.
    for key, name, pos, target in [
        ('Shop_Bakery', '04-Chi-tiet-ngoi-cua.png', (6.5, -12, 7.5), (0, -3.8, 5.3)),
        ('Bench', '05-Chi-tiet-go-kim-loai.png', (1.8, -2.0, 1.4), (0, 0, .48)),
        ('Palm', '06-Chi-tiet-la-dua.png', (4, -6, 8), (.5, 0, 6.2)),
        ('Pine', '07-Chi-tiet-thong.png', (3.5, -5, 5.7), (0, 0, 4.8)),
        ('Island_Hospital', '08-Benh-vien.png', (53, -68, 21), (3, -1, 8)),
        ('West_Aquatic_Centre', '09-Trung-tam-boi.png', (100, -120, 56), (0, 0, 7)),
    ]:
        scene = setup_scene(name, max(80, options.samples), 1600, 1.6)
        instance(scene, key)
        ground(scene, palette, 1200 if key.startswith('West') else 220)
        camera(scene, pos, target, lens=48)
        finish(scene, name)
    (OUT / 'Hero-Images.json').write_text(json.dumps(images, ensure_ascii=False, indent=2), 'utf-8')


def render(options):
    if not bpy.data.collections.get('Shop_Bakery'):
        bpy.ops.wm.open_mainfile(filepath=str(OUT / 'Aurora-Environment-Review.blend'))
    p = bpy.context.preferences.addons['cycles'].preferences
    p.compute_device_type = 'OPTIX'
    p.get_devices()
    for device in p.devices:
        device.use = device.type == 'OPTIX'
    # New scenes use these preferences but still require their own device flag.
    old_setup = setup_scene
    def gpu_setup(*a, **kw):
        scene = old_setup(*a, **kw)
        scene.cycles.device = 'GPU'
        return scene
    globals()['setup_scene'] = gpu_setup
    (OUT / 'Images').mkdir(exist_ok=True)
    catalog = json.loads((OUT / 'Catalog.json').read_text('utf-8'))
    if options.only:
        ids = options.only.split(',')
        catalog = [r for r in catalog if r['id'] in ids]
    elif options.pilot:
        catalog = [r for r in catalog if r['id'] in ('Shop_Bakery', 'Residence_Modern_Loft', 'Palm', 'Pine', 'Park_Shade_Tree', 'Island_Hospital', 'Bench')]
    for row in catalog:
        for view in options.views.split(','):
            path = OUT / 'Images' / (row['id'] + '-' + view + '.png')
            if not path.exists() or options.force:
                solo(row, options, view)
    if options.hero:
        hero_scenes(options)
    print('RENDER_COMPLETE', len(catalog), flush=True)


if __name__ == '__main__':
    options = args()
    if options.phase == 'build':
        build()
    elif options.phase == 'revise':
        revise(options)
    else:
        render(options)
