"""Build metre-scale island fixtures using Blender's SVG and FBX add-ons."""
import hashlib
import math
from pathlib import Path
import sys
import struct
import zlib

import bpy
import numpy as np
from mathutils import Vector

TOOLS = Path(__file__).resolve().parent
sys.path.insert(0, str(TOOLS))
sys.dont_write_bytecode = True
from aurora_geometry import MeshBuffer

OUTPUT = TOOLS.parents[1] / 'Assets/05_DiaHinh/Art/IslandFurnishings'
COLORS = {'hardware': '809391', 'dark': '24383B', 'white': 'F8EBDD',
          'race_red': 'BD3934', 'fabric_teal': '217F78', 'Rubber': '252B2D',
          'timber_honey': 'A77B4D', 'bronze': '957854', 'glass_dark': '324B54',
          'cement': 'AEA79C', 'navy': '253948', 'screen_dark': '233838', 'trail_face':'FFFFFF'}


def ring(mesh, center, axis, major, minor, mat, band=None, segments=36, sides=8):
    axis = Vector(axis).normalized()
    u = axis.cross(Vector((0, 0, 1)) if abs(axis.z) < .9 else Vector((0, 1, 0))).normalized()
    v = axis.cross(u)
    verts = []
    for i in range(segments):
        theta = math.tau * i / segments
        radial = u * math.cos(theta) + v * math.sin(theta)
        for j in range(sides):
            phi = math.tau * j / sides
            verts.append(Vector(center) + (major + minor * math.cos(phi)) * radial + minor * math.sin(phi) * axis)
    for key in ([mat, band] if band else [mat]):
        faces = []
        for i in range(segments):
            if band and (band if (i % (segments // 4)) < 2 else mat) != key:
                continue
            a, b = i * sides, ((i + 1) % segments) * sides
            faces.extend((a + j, b + j, b + (j + 1) % sides, a + (j + 1) % sides) for j in range(sides))
        mesh.add(verts, faces, key, True)


def rescue(mesh):
    mesh.box((0, 0, .04), (.45, .40, .08), 'hardware', .015)
    mesh.box((0, 0, .93), (.12, .12, 1.82), 'hardware', .014)
    mesh.box((0, -.05, 1.73), (.78, .10, .29), 'race_red', .025)
    mesh.text('SOS', (0, -.109, 1.65), .20, 'white')
    ring(mesh, (0, -.15, 1.14), (0, 1, 0), .318, .086, 'race_red', 'white', 40)
    ring(mesh, (0, -.15, 1.14), (0, 1, 0), .433, .011, 'timber_honey')
    for a in range(4):
        t = math.pi * (.25 + a * .5)
        mesh.tube((.375*math.cos(t), -.15, 1.14+.375*math.sin(t)),
                  (.435*math.cos(t), -.15, 1.14+.435*math.sin(t)), .012, 'timber_honey', sides=6)


def mooring(mesh):
    for x in (-.36, .36):
        mesh.box((x, 0, .035), (.42, .46, .07), 'hardware', .02)
        mesh.tube((x, 0, .05), (x*1.14, 0, .45), .135, 'dark', .155, sides=16)
        mesh.tube((x*1.14, 0, .43), (x*1.14, 0, .50), .19, 'dark', sides=16)
    # Spiral on the quay with a free end running to the nearer bitt.
    p = None
    for i in range(96):
        t = math.tau*i/25
        radius = .13 + i*.0035
        q = (.20 + radius*math.cos(t), -.74 + radius*math.sin(t), .027)
        if p:
            mesh.tube(p, q, .026, 'timber_honey', sides=6)
        p = q
    mesh.tube(p, (.43, -.13, .04), .026, 'timber_honey', sides=6)


def telescope(mesh):
    mesh.tube((0,0,0), (0,0,.10), .27, 'hardware', sides=20)
    mesh.tube((0,0,.09), (0,0,1.31), .12, 'fabric_teal', .095, 20)
    for x in (-.15,.15):
        mesh.tube((0,0,1.13),(x,0,1.38), .05, 'hardware')
        mesh.tube((x,0,1.38),(x,0,1.51), .055, 'hardware')
    for x in (-.095,.095):
        mesh.tube((x,-.28,1.54), (x,.26,1.46), .11, 'bronze', .064, 20)
        mesh.tube((x,-.305,1.544), (x,-.295,1.54), .09, 'screen_dark', sides=18)
        mesh.tube((x,.24,1.46),(x,.32,1.45), .062, 'Rubber', sides=16)


def rack(mesh):
    for x in (-1.02, 1.02):
        for y in (-.34,.34):
            mesh.box((x,y,.58), (.065,.065,1.16), 'race_red', .008)
        mesh.box((x,0,1.02), (.075,.75,.07), 'race_red')
    for y in (-.29,.29):
        mesh.box((0,y,.30), (2.10,.07,.09), 'hardware')
    for x in (-.72,-.36,0,.36,.72):
        ring(mesh, (x,0,.63), (1,0,0), .275,.112,'Rubber',segments=32)
        ring(mesh, (x+.09,0,.63), (1,0,0), .285,.012,'dark',segments=28)


def tool_chest(mesh):
    for x in (-.43,.43):
        for y in (-.22,.22):
            mesh.tube((x-.035,y,.085),(x+.035,y,.085), .085,'Rubber',sides=12)
    mesh.box((0,0,.54),(1.05,.58,.78),'race_red',.035)
    mesh.box((0,0,.95),(1.09,.62,.055),'dark',.012)
    for i in range(5):
        z = .30 + i*.13
        mesh.box((0,-.30,z),(.91,.023,.105),'dark',.006)
        mesh.box((0,-.319,z+.032),(.74,.028,.018),'hardware')


def trolley(mesh):
    for x in (-.25,.25):
        for y in (-.39,.39):
            mesh.tube((x-.033,y,.087),(x+.033,y,.087),.087,'Rubber',sides=14)
        mesh.tube((x,.39,.14),(x,.46,.94),.025,'hardware')
        mesh.tube((x,-.46,.22),(x,.39,.22),.025,'hardware')
    for y in (-.44,-.26,-.08,.10,.28,.42):
        mesh.tube((-.25,y,.22),(.25,y,.22),.023,'hardware')
    mesh.tube((-.28,.46,.94),(.28,.46,.94),.031,'fabric_teal')
    mesh.box((0,.42,.63),(.47,.038,.27),'fabric_teal',.018)
    for x,z,w,h,mat in [(-.13,.44,.23,.42,'bronze'),(.12,.48,.22,.50,'fabric_teal')]:
        mesh.box((x,-.05,z),(w,.47,h),mat,.033)
        mesh.box((x,-.04,z+h/2+.018),(.08,.11,.037),'dark',.009)


def fountain(mesh):
    mesh.box((0,0,.05),(.68,.60,.10),'cement',.025)
    mesh.box((0,.08,.62),(.40,.31,1.08),'fabric_teal',.038)
    mesh.box((0,-.13,.92),(.55,.39,.11),'hardware',.028)
    mesh.tube((0,-.22,.972),(0,-.22,.977),.063,'dark',sides=16)
    mesh.tube((0,.0,.97),(0,.0,1.14),.024,'hardware')
    mesh.tube((0,.0,1.14),(0,-.11,1.14),.024,'hardware')
    mesh.tube((0,-.11,1.14),(0,-.11,1.105),.024,'hardware')
    for x in (-.12,-.06,0,.06,.12):
        mesh.box((x,-.083,.46),(.018,.014,.25),'dark')


def bicycle_stand(mesh):
    for x in (-.92,0,.92):
        points = [(x,-.42,0),(x,-.42,.70),(x,-.35,.80),(x,.35,.80),(x,.42,.70),(x,.42,0)]
        for a,b in zip(points,points[1:]):
            mesh.tube(a,b,.029,'hardware',sides=10)
        for y in (-.42,.42):
            mesh.tube((x,y,0),(x,y,.025),.079,'hardware',sides=12)


def fish_pavilion(mesh):
    # Open-sided fish sorting shelter. Ridge parallel to the waterfront.
    for x in (-2.6,0,2.6):
        for y in (-1.36,1.36):
            mesh.box((x,y,.12),(.30,.30,.24),'cement',.02)
            mesh.box((x,y,1.48),(.16,.16,2.64),'timber_honey',.012)
            mesh.tube((x,y,2.28),(x,.76*(1 if y>0 else -1),3.02),.055,'timber_honey',sides=6)
            mesh.tube((x,y,2.78),(x,0,3.38),.077,'hardware',sides=6)
        mesh.box((x,0,2.77),(.15,2.94,.13),'timber_honey')
    for side in (-1,1):
        # Folded sheet, with alternating crests and troughs, overhanging all four sides.
        for i in range(56):
            x0, x1 = -3.03+i*.108, -3.03+(i+1)*.108
            h0,h1 = .03*(i%2), .03*((i+1)%2)
            mesh.polygon([(x0,0,3.44+h0),(x1,0,3.44+h1),(x1,side*1.71,2.78+h1),
                          (x0,side*1.71,2.78+h0)],'hardware',two_sided=True)
        mesh.box((0,side*1.70,2.75),(6.08,.10,.11),'fabric_teal')
    for x in (-1.59,1.56):
        for dx in (-.79,.79):
            for y in (-.35,.35):
                mesh.box((x+dx,y,.44),(.08,.08,.88),'hardware')
        mesh.box((x,0,.94),(1.82,.86,.12),'hardware',.025)
        for dx in (-.43,.43):
            mesh.box((x+dx,0,1.02),(.73,.61,.08),'white',.025)
            for y in (-.29,.29):
                mesh.box((x+dx,y,1.09),(.73,.04,.15),'fabric_teal')
            for edge in (-.34,.34):
                mesh.box((x+dx+edge,0,1.09),(.045,.56,.15),'fabric_teal')
            for fish in range(3):
                mesh.ellipsoid((x+dx-.20+fish*.19,.02,1.09),(.065,.18,.042),'hardware',8,4)


def shelter_solar(mesh):
    # A low rack above the shelter's existing roof, with clearance for drainage.
    for x in (-1.20,1.20):
        for y in (-.40,.40):
            mesh.box((x,y,.052),(.12,.10,.104),'hardware')
    for x in (-.775,.775):
        mesh.box((x,0,.115),(1.52,1.10,.07),'hardware',.013)
        mesh.box((x,0,.159),(1.46,1.04,.018),'dark')
        for i in range(6):
            for j in range(3):
                cx,cy = x-.60+i*.24,-.34+j*.34
                mesh.polygon([(cx-.112,cy-.157,.171),(cx+.112,cy-.157,.171),
                              (cx+.112,cy+.157,.171),(cx-.112,cy+.157,.171)],'navy')


def orientation_table(mesh):
    mesh.tube((0,0,0),(0,0,.12),.39,'cement',sides=24)
    mesh.tube((0,0,.12),(0,0,.84),.28,'timber_honey',.20,sides=16)
    mesh.tube((0,0,.84),(0,0,.92),.63,'bronze',sides=48)
    mesh.tube((0,0,.92),(0,0,.932),.58,'fabric_teal',sides=48)
    ring(mesh,(0,0,.941),(0,0,1),.46,.012,'bronze')
    for i in range(16):
        angle=math.tau*i/16
        v=Vector((math.sin(angle),math.cos(angle),0))
        w=Vector((v.y,-v.x,0))
        if i % 4 == 0:
            long=.42 if i == 0 else .34
            tip=v*long
            for side,mat in ((1,'white'),(-1,'bronze')):
                mesh.polygon([(0,0,.951),tuple(v*.13+w*.065*side+Vector((0,0,.951))),
                              (tip.x,tip.y,.951)],mat,two_sided=True)
        else:
            mesh.tube(tuple(v*.49+Vector((0,0,.941))),tuple(v*.55+Vector((0,0,.941))),.005,'white',sides=6)
    # Raised cardinal letters remain readable when viewed from the near side of the table.
    letters = {
        (0,.516): [[(-1,-1),(-1,1),(1,-1),(1,1)]],
        (.516,0): [[(1,1),(-1,1),(-1,-1),(1,-1)], [(-1,0),(.65,0)]],
        (0,-.516): [[(1,1),(-.85,1),(-1,.7),(-.95,.2),(.9,-.18),(1,-.7),(.85,-1),(-1,-1)]],
        (-.516,0): [[(-1,1),(-.55,-1),(0,.05),(.55,-1),(1,1)]]}
    for (x,y),paths in letters.items():
        for path in paths:
            for a,b in zip(path,path[1:]):
                mesh.tube((x+.026*a[0],y+.038*a[1],.945),(x+.026*b[0],y+.038*b[1],.945),.0055,'white',sides=6)


def trail_sign(mesh):
    for x in (-.38,.38):
        mesh.box((x,0,.76),(.11,.15,1.52),'timber_honey',.015)
    mesh.box((0,0,1.45),(1.03,.15,1.02),'timber_honey',.035)
    mesh.box((0,-.082,1.45),(.91,.018,.90),'fabric_teal',.01)
    stencil = MeshBuffer(mesh.palette)
    before = set(bpy.data.objects)
    bpy.ops.import_curve.svg(filepath=str(TOOLS/'aurora_coast_emblem.svg'))
    curves = [o for o in set(bpy.data.objects)-before if o.type == 'CURVE']
    if not curves:
        raise RuntimeError('The SVG add-on did not import the island crest.')
    points, polygons = [], []
    for obj in curves:
        evaluated = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
        data = evaluated.to_mesh()
        offset = len(points)
        points.extend(evaluated.matrix_world @ v.co for v in data.vertices)
        data.calc_loop_triangles()
        polygons.extend(tuple(offset+i for i in p.vertices) for p in data.loop_triangles)
        evaluated.to_mesh_clear()
    left,right = min(v.x for v in points),max(v.x for v in points)
    bottom = min(v.y for v in points)
    s = .69/(right-left)
    vertices = [((p.x-(left+right)/2)*s,-.095,1.29+(p.y-bottom)*s) for p in points]
    stencil.add(vertices,polygons,'white')
    stencil.text('A U R O R A', (0,-.097,1.13), .115, 'white')
    stencil_obj = stencil.finish('Print stencil',bpy.context.scene.collection)
    stencil_obj.data.calc_loop_triangles()
    # Print the fine artwork onto a single UV-mapped panel so mesh LODs cannot erase letters.
    size = 512
    pixels = np.empty((size,size,3),dtype=np.uint8)
    pixels[:]=(37,94,87)
    points = np.array([((v.co.x/.91+.5)*size,(1-(v.co.z-1)/.90)*size) for v in stencil_obj.data.vertices])
    for tri in stencil_obj.data.loop_triangles:
        a,b,c = points[list(tri.vertices)]
        left,top = np.maximum(0,np.floor(np.minimum(np.minimum(a,b),c)).astype(int))
        right,bottom = np.minimum(size-1,np.ceil(np.maximum(np.maximum(a,b),c)).astype(int))
        if right<left or bottom<top: continue
        yy,xx = np.mgrid[top:bottom+1,left:right+1] + .5
        edges = [(q[0]-p[0])*(yy-p[1]) - (q[1]-p[1])*(xx-p[0]) for p,q in ((a,b),(b,c),(c,a))]
        pixels[top:bottom+1,left:right+1][np.all(np.array(edges)>=0,axis=0)|np.all(np.array(edges)<=0,axis=0)] = (241,232,199)
    def chunk(name,data):
        return struct.pack('>I',len(data))+name+data+struct.pack('>I',zlib.crc32(name+data))
    rows=b''.join(b'\x00'+row.tobytes() for row in pixels)
    (OUTPUT/'TrailMarkerPrint.png').write_bytes(b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>2I5B',size,size,8,2,0,0,0))+
        chunk(b'IDAT',zlib.compress(rows,9))+chunk(b'IEND',b''))
    bpy.data.objects.remove(stencil_obj,do_unlink=True)
    mesh.polygon([(-.454,-.098,1.001),(.454,-.098,1.001),(.454,-.098,1.899),(-.454,-.098,1.899)],'trail_face')
    for obj in curves:
        bpy.data.objects.remove(obj,do_unlink=True)


def transit_depot(mesh):
    # Three independent drive-through berths. Blender +Y is the landward side.
    for i, lane_y in enumerate((-13,1,15)):
        y=lane_y+4.4
        mesh.box((0,y,.08),(46,3.9,.16),'cement',.06)
        for x in (-20,-10,0,10,20):
            mesh.box((x,y+.60,2.72),(.22,.32,5.12),'hardware',.025)
            mesh.tube((x,y+.6,4.0),(x,y-1.72,5.30),.10,'hardware',sides=8)
            mesh.tube((x,y+.6,4.0),(x,y+2.16,5.58),.09,'hardware',sides=8)
        mesh.box((0,y,5.42),(49,7.0,.23),'fabric_teal',.04)
        for x in range(-24,25,2):
            mesh.box((x,y,5.55),(.055,6.9,.045),'hardware')
        for x in (-16,12):
            mesh.box((x,y+.75,.65),(4.2,.62,.15),'timber_honey')
            for a in (-1.6,1.6):
                mesh.box((x+a,y+.75,.40),(.16,.42,.48),'dark')
        mesh.box((0,y-2.75,4.78),(4.6,.12,.83),'navy')
        mesh.text('A0'+str(i+1),(0,y-2.83,4.53),.62,'white')
        for x in (-33,-20,-7,6,19,32):
            mesh.box((x,lane_y-2.15,.016),(6.6,.14,.028),'white')
        mesh.box((0,lane_y+2.00,.018),(57,.14,.03),'yellow' if 'yellow' in mesh.palette else 'white')
        for x in (-41,40):
            mesh.box((x,lane_y,.02),(3.4,.31,.03),'white')
            mesh.polygon([(x-3.2,lane_y,.04),(x-1.3,lane_y-.80,.04),(x-1.3,lane_y+.80,.04)],'white')
    for x in (-30,29):
        for y in range(-14,26,2):
            mesh.box((x,y,.02),(3.2,.62,.04),'white')
    mesh.box((0,30,.16),(97,13,.32),'cement',.09)
    mesh.box((0,31,3.7),(92,9.0,7.0),'cement',.10)
    mesh.box((0,25.94,3.5),(90,.25,5.7),'navy',.035)
    for x in range(-44,45,3):
        mesh.box((x,25.72,3.4),(.11,.18,5.9),'hardware')
    for x in (-32,-16,0,16,32):
        mesh.box((x,25.50,1.98),(3.2,.15,3.35),'glass_dark')
        mesh.box((x,25.36,1.85),(.085,.14,3.0),'hardware')
    mesh.box((0,29,7.33),(99,17,.39),'fabric_teal',.07)
    mesh.box((0,21.05,7.08),(48,.22,1.52),'dark',.02)
    mesh.text('AURORA   |   BUS TERMINAL',(0,20.91,6.72),1.03,'white')


def build():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    palette = {}
    for key, rgb in COLORS.items():
        name = 'AR_' + key + '_' + hashlib.sha1(key.encode()).hexdigest()[:7]
        mat = bpy.data.materials.new(name)
        mat.diffuse_color = tuple((int(rgb[i:i+2],16)/255)**2.2 for i in (0,2,4)) + (1,)
        palette[key] = mat
    OUTPUT.mkdir(parents=True, exist_ok=True)
    models = {'RescueStation':rescue, 'MooringBitts':mooring, 'ViewingScope':telescope,
              'PitTyreRack':rack, 'PitToolChest':tool_chest, 'BaggageTrolley':trolley,
              'DrinkingFountain':fountain, 'CycleStands':bicycle_stand, 'TrailMarker':trail_sign}
    models.update(FishPavilion=fish_pavilion, ShelterSolar=shelter_solar, OrientationTable=orientation_table)
    models['TransitDepot'] = transit_depot
    if '--' in sys.argv:
        models = {key:models[key] for key in sys.argv[sys.argv.index('--')+1:]}
    for name, make in models.items():
        buf = MeshBuffer(palette)
        make(buf)
        obj = buf.finish(name, bpy.context.scene.collection)
        if name == 'TrailMarker':
            for poly in obj.data.polygons:
                if obj.data.materials[poly.material_index] != palette['trail_face']: continue
                for loop in poly.loop_indices:
                    v=obj.data.vertices[obj.data.loops[loop].vertex_index].co
                    obj.data.uv_layers.active.data[loop].uv=(v.x/.91+.5,(v.z-1)/.90)
        bpy.ops.object.select_all(action='DESELECT')
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.export_scene.fbx(filepath=str(OUTPUT/(name+'.fbx')), use_selection=True,
            object_types={'MESH'}, apply_scale_options='FBX_SCALE_UNITS',
            axis_forward='-Z', axis_up='Y', add_leaf_bones=False, bake_anim=False)
        print(f'{name}: {len(obj.data.polygons)} faces')
        bpy.data.objects.remove(obj,do_unlink=True)


if __name__ == '__main__':
    build()
