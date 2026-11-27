"""Original, metre-scale Aurora airport and regional jet geometry.

Z up, aircraft nose -Y. All geometry is authored here; no downloaded meshes.
The jet is an original Aurora livery/shape using A320-class proportions.
"""
import math
import random

import bpy
from mathutils import Vector

from aurora_geometry import MeshBuffer

TAU = math.tau
PALETTE = {}


def mesh(name, buf, collection, parent=None):
    obj = buf.finish(name, collection)
    obj.parent = parent
    return obj


def line(buf, points, width, mat, z=None):
    """Flat ribbon, with shared mitered edges and no cylindrical paint geometry."""
    verts = []
    for i, p in enumerate(points):
        a, b = Vector(points[max(0, i-1)]), Vector(points[min(len(points)-1, i+1)])
        d = (b-a).normalized()
        n = Vector((-d.y, d.x, 0)) * width / 2
        p = Vector(p)
        if z is not None:
            p.z = z
        verts.extend((tuple(p-n), tuple(p+n)))
    buf.add(verts, [(2*i, 2*i+2, 2*i+3, 2*i+1) for i in range(len(points)-1)], mat)


def text(buf, words, pos, size, mat, rotation=(math.pi/2, 0, 0), align="CENTER"):
    curve = bpy.data.curves.new("Lettering", "FONT")
    curve.body, curve.size, curve.align_x = words, size, align
    curve.resolution_u = 4
    # Local system font is packed into the .blend by the build script.
    for font in bpy.data.fonts:
        if "DejaVu" in font.name or "Arial" in font.name:
            curve.font = font
            break
    obj = bpy.data.objects.new("Lettering", curve)
    bpy.context.scene.collection.objects.link(obj)
    obj.location, obj.rotation_euler = pos, rotation
    graph = bpy.context.evaluated_depsgraph_get()
    graph.update()
    evaluated = obj.evaluated_get(graph)
    data = evaluated.to_mesh()
    buf.add([tuple(obj.matrix_world @ v.co) for v in data.vertices],
            [tuple(p.vertices) for p in data.polygons], mat)
    evaluated.to_mesh_clear()
    bpy.data.objects.remove(obj, do_unlink=True)
    bpy.data.curves.remove(curve)


def closed_loft(buf, rows, mat, smooth=True):
    n = len(rows[0])
    verts = [p for row in rows for p in row]
    faces = [tuple(reversed(range(n))), tuple(range(len(verts)-n, len(verts)))]
    faces += [(i*n+j, i*n+(j+1)%n, (i+1)*n+(j+1)%n, (i+1)*n+j)
              for i in range(len(rows)-1) for j in range(n)]
    buf.add(verts, faces, mat, [False, False] + [smooth]*(len(faces)-2))


FUSELAGE = [
    (-18.785, .055, 3.43), (-18.60, .39, 3.48), (-18.22, .77, 3.60),
    (-17.65, 1.12, 3.82), (-16.95, 1.49, 4.03), (-16.15, 1.76, 4.18),
    (-15.15, 1.92, 4.25), (-13.5, 1.975, 4.28), (8.8, 1.975, 4.28),
    (11.2, 1.84, 4.36), (13.2, 1.47, 4.53), (15.1, .96, 4.74),
    (16.6, .50, 4.94), (17.9, .22, 5.08), (18.785, .045, 5.15),
]


def _profile_slopes(component):
    h = [b[0]-a[0] for a,b in zip(FUSELAGE,FUSELAGE[1:])]
    d = [(b[component]-a[component])/step for a,b,step in zip(FUSELAGE,FUSELAGE[1:],h)]
    slopes = [d[0]]
    for i in range(1,len(FUSELAGE)-1):
        if d[i-1]*d[i] <= 0:
            slopes.append(0)
        else:
            w1,w2 = 2*h[i]+h[i-1],h[i]+2*h[i-1]
            slopes.append((w1+w2)/(w1/d[i-1]+w2/d[i]))
    slopes.append(d[-1])
    return slopes


PROFILE_SLOPES = {c:_profile_slopes(c) for c in (1,2)}


def profile(y):
    for i,(a, b) in enumerate(zip(FUSELAGE, FUSELAGE[1:])):
        if a[0] <= y <= b[0]:
            h = b[0]-a[0]
            t = (y-a[0])/h
            # Shape-preserving Hermite interpolation has continuous tangents at
            # every station; per-segment smoothstep makes the radome scalloped.
            return tuple((2*t**3-3*t*t+1)*a[c]+(t**3-2*t*t+t)*h*PROFILE_SLOPES[c][i]
                         +(-2*t**3+3*t*t)*b[c]+(t**3-t*t)*h*PROFILE_SLOPES[c][i+1] for c in (1,2))
    return FUSELAGE[0][1:] if y < FUSELAGE[0][0] else FUSELAGE[-1][1:]


def skin(side, y, z, lift=.012):
    r, center = profile(y)
    rz = r * 1.015
    x = r * math.sqrt(max(.005, 1-((z-center)/rz)**2))
    return (side*(x+lift), y, z)


def skin_patch(buf, side, yz, mat, lift=.015, resolution=1):
    if resolution > 1:
        verts,faces = [],[]
        for k in range(1,len(yz)-1):
            a,b,c = yz[0],yz[k],yz[k+1]
            indices = {}
            for i in range(resolution+1):
                for j in range(resolution+1-i):
                    u,v = i/resolution,j/resolution
                    y,z = [a[n]*(1-u-v)+b[n]*u+c[n]*v for n in (0,1)]
                    indices[i,j] = len(verts)
                    verts.append(skin(side,y,z,lift))
            for i in range(resolution):
                for j in range(resolution-i):
                    f = (indices[i,j],indices[i+1,j],indices[i,j+1])
                    faces.append(f if side > 0 else tuple(reversed(f)))
                    if i+j < resolution-1:
                        f = (indices[i+1,j],indices[i+1,j+1],indices[i,j+1])
                        faces.append(f if side > 0 else tuple(reversed(f)))
        buf.add(verts,faces,mat,True)
        return
    points = [skin(side, y, z, lift) for y, z in yz]
    buf.polygon(points if side > 0 else list(reversed(points)), mat)


def skin_outline(buf, side, yz, mat="Seal", radius=.012, lift=.024):
    for a,b in zip(yz,yz[1:]+yz[:1]):
        count = max(1,math.ceil(math.dist(a,b)/.20))
        points = [skin(side,a[0]+(b[0]-a[0])*i/count,a[1]+(b[1]-a[1])*i/count,lift)
                  for i in range(count+1)]
        for p,q in zip(points,points[1:]):
            buf.tube(p,q,radius,mat,sides=5)


def rounded_rect(y, z, w, h, r, steps=4):
    points = []
    for cy, cz, start in [(y+w/2-r, z+h/2-r, 0), (y-w/2+r, z+h/2-r, 90),
                          (y-w/2+r, z-h/2+r, 180), (y+w/2-r, z-h/2+r, 270)]:
        for i in range(steps+1):
            a = math.radians(start + i*90/steps)
            points.append((cy+r*math.cos(a), cz+r*math.sin(a)))
    return points


def airfoil(buf, stations, mat="Airframe", samples=24):
    """Symmetric airfoil at span stations (x, leading_y, chord, z, thickness)."""
    us = [(1-math.cos(math.pi*i/samples))/2 for i in range(samples+1)]
    perimeter = [(u, 1) for u in us] + [(u, -1) for u in reversed(us[1:-1])]
    rows = []
    for x, leading, chord, z, thickness in stations:
        row = []
        for u, side in perimeter:
            half = 5*thickness*(.2969*math.sqrt(u)-.126*u-.3516*u*u+.2843*u**3-.1036*u**4)
            # Keep a narrow trailing edge instead of coincident vertices.
            half = max(.0015, half*chord)
            row.append((x, leading+chord*u, z+side*half))
        rows.append(row)
    closed_loft(buf, rows, mat)


def nacelle(buf, x, detail):
    sides = 64 if detail == 0 else 40 if detail == 1 else 20
    z = 2.53
    # Nose is open. The inside is a separate annulus with a recessed visible fan.
    rings = [(-7.30, 1.13), (-7.42, 1.16), (-7.45, 1.22), (-7.39, 1.29),
             (-7.19, 1.35), (-6.75, 1.38), (-5.6, 1.35), (-4.4, 1.23),
             (-3.55, 1.02), (-3.18, .85)]
    rows = [[(x+r*math.cos(TAU*i/sides), y, z+r*math.sin(TAU*i/sides))
             for i in range(sides)] for y, r in rings]
    first_material = len(buf.face_material)
    faces = [(k*sides+i+sides,k*sides+(i+1)%sides+sides,k*sides+(i+1)%sides,k*sides+i)
             for k in range(len(rows)-1) for i in range(sides)]
    buf.add([p for row in rows for p in row],faces,"Teal",True)
    buf.face_material[first_material:first_material+4*sides] = ["Aluminium"]*(4*sides)
    inner = [(-7.3, 1.13), (-6.95, 1.08), (-6.63, 1.04)]
    verts = [(x+r*math.cos(TAU*i/sides),y,z+r*math.sin(TAU*i/sides))
             for y,r in inner for i in range(sides)]
    faces = [(k*sides+i,k*sides+(i+1)%sides,(k+1)*sides+(i+1)%sides,(k+1)*sides+i)
             for k in range(len(inner)-1) for i in range(sides)]
    buf.add(verts,faces,"Intake",True)
    buf.tube((x, -6.59, z), (x, -6.53, z), 1.04, "Seal", sides=sides)
    for i in range(24 if detail < 2 else 12):
        a = TAU*i/(24 if detail < 2 else 12)
        radial = [(.22,-.18),(.38,-.12),(.57,-.03),(.76,.07),(.94,.19),(1.025,.24)]
        verts = []
        for r,twist in radial:
            for edge in (0,1):
                phi = a+twist+edge*(.14+.04*r)
                verts.append((x+r*math.cos(phi),-6.69+r*.16+edge*.055,z+r*math.sin(phi)))
        buf.add(verts,[(2*j+2,2*j+3,2*j+1,2*j) for j in range(len(radial)-1)],"Fan",True)
    buf.tube((x, -6.69, z), (x, -7.05, z), .25, "Aluminium", .035, sides=24)
    # Exhaust ring and plug: open rear geometry, not a solid cap.
    buf.tube((x, -4.15, z), (x, -2.78, z), .71, "Exhaust", .54, sides=sides, cap=False)
    buf.tube((x, -2.79, z), (x, -2.72, z), .54, "Seal", sides=sides)
    buf.tube((x, -3.35, z), (x, -2.17, z), .36, "Exhaust", .025, sides=24)
    for y in (-6.65, -4.55):
        if detail < 2:
            radius = 1.382 if y < -6 else 1.249
            points = [(x+radius*math.cos(TAU*i/64), y, z+radius*math.sin(TAU*i/64)) for i in range(65)]
            for a, b in zip(points, points[1:]):
                buf.tube(a, b, .008, "Seal", sides=4)
    # Pylon intersects the wing root in a deliberate structural joint.
    closed_loft(buf, [[(x-.16,-5.45,3.55),(x+.16,-5.45,3.55),
                       (x+.16,-2.4,3.67),(x-.16,-2.4,3.67)],
                      [(x-.10,-4.2,4.14),(x+.10,-4.2,4.14),
                       (x+.10,-.9,4.14),(x-.10,-.9,4.14)]], "Airframe", False)


def wheel(buf, center, radius, width, detail):
    x, y, z = center
    sides = 36 if detail == 0 else 24 if detail == 1 else 12
    ring_profile = [(-width/2, .74), (-width*.46, .91), (-width*.32, 1),
                    (width*.32, 1), (width*.46, .91), (width/2, .74)]
    for (a, ra), (b, rb) in zip(ring_profile, ring_profile[1:]):
        buf.tube((x+a,y,z),(x+b,y,z), radius*ra,"Rubber",radius*rb,sides=sides,cap=False)
    for side in (-1, 1):
        face = x+side*(width/2+.002)
        buf.tube((face,y,z),(face+side*.018,y,z),radius*.74,"Rubber",sides=sides)
        buf.tube((face+side*.02,y,z),(face+side*.027,y,z),radius*.49,"Aluminium",sides=sides)
        buf.tube((face+side*.03,y,z),(face+side*.04,y,z),radius*.33,"GearSteel",sides=sides)
        if detail == 0:
            for i in range(10):
                a = TAU*i/10
                buf.tube((face+side*.032,y+radius*.39*math.cos(a),z+radius*.39*math.sin(a)),
                         (face+side*.04,y+radius*.39*math.cos(a),z+radius*.39*math.sin(a)),
                         radius*.035,"Seal",sides=6)
    if detail == 0:
        for lateral in (-.23, 0, .23):
            points = [(x+width*lateral,y+radius*1.002*math.cos(TAU*i/sides),
                       z+radius*1.002*math.sin(TAU*i/sides)) for i in range(sides+1)]
            for a,b in zip(points,points[1:]):
                buf.tube(a,b,.006,"Seal",sides=4)


def aircraft(collection, level):
    body, details, gear = [MeshBuffer(PALETTE) for _ in range(3)]
    sides, steps = [(96, 5), (64, 3), (32, 2)][level]
    stations = []
    for a,b in zip(FUSELAGE,FUSELAGE[1:]):
        for i in range(steps if b[0]-a[0] < 4 else max(steps, int(b[0]-a[0]))):
            t = i/(steps if b[0]-a[0] < 4 else max(steps,int(b[0]-a[0])))
            y = a[0]+(b[0]-a[0])*t
            r,z = profile(y)
            stations.append((y,r,z))
    stations.append(FUSELAGE[-1])
    rows = [[(r*math.cos(TAU*j/sides),y,z+r*1.015*math.sin(TAU*j/sides)) for j in range(sides)]
            for y,r,z in stations]
    closed_loft(body,rows,"Airframe")
    for side in (-1,1):
        # Curved belly livery follows the actual fuselage instead of floating plates.
        for i in range(len(stations)-1):
            ya,ra,za = stations[i]
            yb,rb,zb = stations[i+1]
            for j in range(16 if level < 2 else 6):
                n = 16 if level < 2 else 6
                aa,ab = -.83+j*.77/n, -.83+(j+1)*.77/n
                points = [(side*(r+.008)*math.cos(a),y,z+(r*1.015+.008)*math.sin(a))
                          for y,r,z,a in [(ya,ra,za,aa),(yb,rb,zb,aa),(yb,rb,zb,ab),(ya,ra,za,ab)]]
                body.polygon(points if side > 0 else list(reversed(points)),"Navy")
        for i in range(29):
            y = -12.8+i*.795
            if abs(y+1.1) < .5 or abs(y-1.05) < .5:
                continue
            shape = rounded_rect(y,4.91,.36,.49,.14,4 if level == 0 else 2)
            skin_patch(details,side,rounded_rect(y,4.91,.414,.546,.16,3),"WindowRim",.017)
            skin_patch(details,side,shape,"CabinGlass",.027)
            if level == 0:
                skin_patch(details,side,rounded_rect(y,4.99,.25,.16,.05,2),"GlassHighlight",.030)
        for y in (-13.96,10.45):
            yz = rounded_rect(y,4.22,.88,1.84,.20,5 if level < 2 else 2)
            skin_outline(details,side,yz,radius=.012 if level < 2 else .018)
            skin_patch(details,side,rounded_rect(y,4.73,.23,.30,.09,3),"CabinGlass",.034)
            skin_patch(details,side,[(y-.14,4.03),(y+.12,4.03),(y+.12,4.07),(y-.14,4.07)],"Red",.037)
        for y in (-1.08,1.08):
            skin_outline(details,side,rounded_rect(y,4.53,.66,1.11,.10,3),radius=.01)
        # Six cockpit panes conform to the nose curvature; black gaskets separate each pane.
        def windshield_center(y):
            radius,center = profile(y)
            return (y,center+radius*1.015*math.sqrt(1-(.085/radius)**2))
        panes = [[windshield_center(-17.84),(-16.80,4.71),(-16.55,5.32),windshield_center(-17.30)],
                 [(-16.72,4.70),(-15.95,4.76),(-15.74,5.40),(-16.47,5.34)],
                 [(-15.85,4.77),(-15.36,4.82),(-15.26,5.32),(-15.66,5.39)]]
        for pane in panes:
            skin_patch(details,side,pane,"CockpitGlass",.038,6 if level < 2 else 3)
            skin_outline(details,side,pane,radius=.016,lift=.038)
        if level < 2:
            details.tube(skin(side,-17.20,4.61,.065),skin(side,-16.85,4.93,.065),.013,"Seal",sides=6)
        if level < 2:
            for y in ((-16.0,-14.5,-11,-7,-3,3,7,11,14.5) if side > 0 else ()):
                r,z = profile(y)
                # Restrained panel seams are only on the lower hull.
                pts = [(r*math.cos(a),y,z+r*1.015*math.sin(a)) for a in
                       [math.pi+math.pi*j/24 for j in range(25)]]
                for a,b in zip(pts,pts[1:]):
                    details.tube(a,b,.0035,"PanelSeam",sides=4)
            # Cargo doors and static ports.
            for y in (-8.5,8):
                skin_outline(details,side,rounded_rect(y,3.20,1.55,1.02,.15,3),"PanelSeam",.008)
            for y in (-15.6,11.6):
                skin_patch(details,side,rounded_rect(y,3.8,.19,.12,.04,2),"Aluminium",.025)
        # Cambered swept main wings, with a structural root and raised sharklet.
        stations_w = [(side*1.45,-5.1,6.55,3.16,.095),(side*5.4,-3.65,5.0,3.31,.085),
                      (side*10.9,-.24,2.75,3.71,.075),(side*16.95,3.30,1.14,4.45,.065)]
        airfoil(body,stations_w,"Wing",24 if level == 0 else 14 if level == 1 else 8)
        airfoil(body,[(side*16.88,3.35,1.08,4.43,.07),
                     (side*17.62,3.79,.77,5.87,.06),
                     (side*17.90,4.35,.42,6.51,.055)],"Teal",12 if level < 2 else 6)
        airfoil(body,[(side*.72,11.0,4.45,5.0,.075),(side*6.11,14.43,1.21,5.72,.07)],
                "Wing",18 if level < 2 else 8)
        if level < 2:
            for x,y,ch,z,t in stations_w[:-1]:
                details.tube((x,y+ch*.74,z+.08),(x+side*.22,y+ch*.75,z+.08),.016,"PanelSeam",sides=4)
            for frac in (.22,.70,.89):
                points = [(x,y+ch*frac,z+ch*.04+.008) for x,y,ch,z,t in stations_w]
                for a,b in zip(points,points[1:]):
                    details.tube(a,b,.009,"PanelSeam",sides=4)
            for x,y,ch,z,t in stations_w[1:-1]:
                details.tube((x,y+ch*.70,z+.07),(x,y+ch*.96,z+.018),.009,"PanelSeam",sides=4)
            for x,y in [(3.8,2.0),(6.4,3.0),(9,4.0)]:
                details.ellipsoid((side*x,y,3.03+(x-3.8)*.06),(.15,.79,.19),"Wing",12,6)
        nacelle(body,side*5.72,level)
        # Independent gear buffers keep pivoted assemblies available in the FBX.
        for wx in (side*3.27,side*3.88):
            wheel(gear,(wx,.80,.61),.61,.39,level)
        gear.tube((side*3.57,.8,.61),(side*3.57,.8,2.76),.095,"GearSteel",sides=16)
        gear.tube((side*3.57,.8,1.22),(side*3.57,.8,2.22),.133,"Airframe",sides=14)
        gear.tube((side*3.57,.8,2.4),(side*1.68,1.65,2.85),.075,"GearSteel",sides=12)
        gear.tube((side*3.57,.8,.67),(side*3.57,1.25,1.55),.045,"GearSteel",sides=10)
        gear.tube((side*3.57,1.25,1.55),(side*3.57,.8,1.99),.045,"GearSteel",sides=10)
        gear.box((side*3.72,.82,2.19),(.075,1.05,.83),"Airframe",.025)
        details.ellipsoid((side*17.89,4.48,6.48),(.065,.12,.06),"NavRed" if side < 0 else "NavGreen",12,6)
        if level < 2:
            # Brand reads forward on both sides, without a real airline trademark.
            rotation = (math.pi/2,0,side*math.pi/2)
            text(details,"AURORA",(side*2.007,-6.8,5.35),.70,"Teal",rotation)
            text(details,"ISLAND AIR",(side*2.012,-6.8,5.13),.18,"Navy",rotation)
            text(details,"AU-320",(side*1.91,8.7,5.26),.22,"Navy",rotation)
    # Swept vertical stabilizer has an airfoil section with a narrow leading edge.
    rows = []
    for z,lead,chord,thick in [(5.0,8.0,7.4,.25),(8.0,10.8,5.15,.19),(11.76,13.72,2.65,.08)]:
        rows.append([(-thick,lead,z),(thick,lead,z),(thick*.6,lead+chord,z),(-thick*.6,lead+chord,z)])
    closed_loft(body,rows,"Teal")
    for side in (-1,1):
        for points,paint in [
            ([(side*.192,11.1,8.3),(side*.097,14.13,11.15),
              (side*.094,15.19,11.15),(side*.19,12.12,8.3)],"Airframe"),
            ([(side*.194,12.23,8.3),(side*.09,15.31,11.15),
              (side*.084,15.78,11.15),(side*.187,12.74,8.3)],"Gold")]:
            details.polygon(list(reversed(points)) if side > 0 else points,paint)
    for x in (-.25,.25):
        wheel(gear,(x,-13.3,.39),.39,.22,level)
    gear.tube((0,-13.3,.39),(0,-13.3,2.79),.073,"GearSteel",sides=14)
    gear.tube((0,-13.3,1.18),(0,-13.3,2.30),.098,"Airframe",sides=14)
    gear.tube((0,-13.3,1.0),(0,-12.5,2.62),.05,"GearSteel",sides=10)
    gear.box((0,-13.64,1.49),(.56,.075,.94),"Airframe",.025)
    details.ellipsoid((0,-.1,6.31),(.12,.19,.07),"NavRed",12,6)
    details.ellipsoid((0,15.9,6.18),(.09,.12,.09),"NavWhite",12,6)
    for y,z in [(-5,6.23),(6.4,6.24)]:
        details.box((0,y,z+.17),(.07,.42,.32),"Airframe",.02)
    root = bpy.data.objects.new(f"LOD{level}",None)
    collection.objects.link(root)
    result = [mesh(f"Airframe_LOD{level}",body,collection,root),
              mesh(f"Windows_Details_LOD{level}",details,collection,root),
              mesh(f"LandingGear_LOD{level}",gear,collection,root)]
    return root,result


def runway(collection):
    objects = []
    # Chunked so a distant runway does not submit a single kilometre-wide mesh.
    for i in range(11):
        center = -1000+i*200
        b = MeshBuffer(PALETTE)
        b.box((0,center,-.16),(53,200,.29),"Shoulder")
        b.box((0,center,-.045),(45,200,.09),"Asphalt")
        for side in (-1,1):
            b.box((side*21.85,center,.009),(.45,200,.016),"WhitePaint")
        for y in range(int(center-90),int(center+100),60):
            if abs(y) < 960:
                b.box((0,y,.014),(.90,30,.012),"WhitePaint")
        objects.append(mesh(f"Runway_Chunk_{i:02}",b,collection))
    b = MeshBuffer(PALETTE)
    for end in (-1,1):
        for side in (-1,1):
            for n in range(6):
                b.box((side*(3+n*2.6),end*1075,.019),(1.8,30,.014),"WhitePaint")
            b.box((side*8.5,end*795,.018),(6,45,.014),"WhitePaint")
            for offset,count in [(150,3),(450,2),(600,1)]:
                for n in range(count):
                    b.box((side*(8.5+n*2.7),end*(1100-offset),.02),(1.8,22.5,.014),"WhitePaint")
        text(b,"18" if end < 0 else "36",(0,end*1022,.023),10.5,"WhitePaint",
             (0,0,0 if end < 0 else math.pi))
        # Restrained, irregular touchdown wear: dark translucent-looking paint geometry.
        rng = random.Random(120+end)
        for k in range(70):
            x = rng.choice((-1,1))*rng.uniform(2.5,6.2)
            y = end*rng.uniform(660,1030)
            b.box((x,y,.025),(rng.uniform(.07,.32),rng.uniform(3,24),.003),"Skid")
    objects.append(mesh("Thresholds_AimingPoints_Rubber",b,collection))
    b = MeshBuffer(PALETTE)
    for side in (-1,1):
        for y in range(-1080,1081,60):
            b.tube((side*23.8,y,0),(side*23.8,y,.18),.08,"GearSteel",sides=8)
            b.ellipsoid((side*23.8,y,.22),(.10,.10,.07),"NavWhite",10,5)
    for end in (-1,1):
        for x in range(-20,21,2):
            b.box((x,end*1098,.08),(.19,.23,.13),"NavGreen" if end < 0 else "NavRed",.02)
    objects.append(mesh("Runway_Edge_Threshold_Lights",b,collection))
    return objects


def apron(collection):
    b = MeshBuffer(PALETTE)
    # Runway at X=0; parallel taxiway at X=150; apron from X=178 to 338.
    b.box((150,0,-.055),(23,2060,.11),"Asphalt")
    for y in (-900,-300,300,900):
        b.box((82.5,y,-.053),(112,23,.106),"Asphalt")
    objects = [mesh("Taxiway_Pavement",b,collection)]
    b = MeshBuffer(PALETTE)
    for ix in range(16):
        for iy in range(32):
            b.box((183+ix*10,-155+iy*10,-.046),(9.97,9.97,.092),
                  "Concrete" if (ix*13+iy*7)%7 else "ConcreteAlt")
    b.box((169.75,0,-.05),(16.5,320,.10),"Concrete")
    # Paved maintenance forecourt joins the main apron to the open hangar bay.
    for ix in range(8):
        for iy in range(6):
            b.box((227+(ix+.5)*9.25,160+(iy+.5)*(53/6),-.046),
                  (9.22,53/6-.03,.092),"Concrete")
    objects.append(mesh("Apron_Concrete_ExpansionJoints",b,collection))
    b = MeshBuffer(PALETTE)
    line(b,[(150,-1020,.018),(150,1020,.018)],.15,"YellowPaint")
    for y in (-900,-300,300,900):
        line(b,[(20,y,.019),(125,y,.019),(140,y-7,.019),(150,y-22,.019)],.15,"YellowPaint")
        for x in (62,62.3,62.6,62.9):
            if x < 62.5:
                b.box((x,y,.022),(.15,23,.014),"YellowPaint")
            else:
                for dy in range(-11,12,2):
                    b.box((x,y+dy,.022),(.15,1,.014),"YellowPaint")
    # Apron exit is a direct, open connector, without buildings on the taxilane.
    for y in (-130,130):
        line(b,[(150,y-18,.019),(157,y-4,.019),(175,y,.019),(255,y,.019)],.18,"YellowPaint")
    line(b,[(264,132,.019),(264,206,.019)],.18,"YellowPaint")
    for gate,y in enumerate((-72,-24,24,72),1):
        line(b,[(178,y,.019),(311,y,.019)],.18,"YellowPaint")
        b.box((310,y,.025),(.30,5,.02),"YellowPaint")
        for side in (-1,1):
            line(b,[(255,y+side*22,.02),(312,y+side*22,.02),(316,y+side*16,.02)],.16,"RedPaint")
        text(b,f"A{gate}",(316,y-2,.028),3.0,"YellowPaint",(0,0,math.pi/2))
    # Ground vehicle lane behind the aircraft noses, outside the wing envelopes.
    for x in (320,328):
        line(b,[(x,-150,.022),(x,150,.022)],.12,"WhitePaint")
    for y in range(-145,150,8):
        b.box((324,y,.025),(.14,3.7,.012),"WhitePaint")
    objects.append(mesh("Taxi_Apron_Markings",b,collection))
    b = MeshBuffer(PALETTE)
    for y in range(-990,1000,30):
        for x in (137.5,162.5):
            if any(abs(y-q)<15 for q in (-900,-300,300,900)):
                continue
            b.tube((x,y,0),(x,y,.28),.055,"GearSteel",sides=8)
            b.ellipsoid((x,y,.30),(.065,.065,.06),"TaxiBlue",8,5)
    for y in (-900,-300,300,900):
        for x in (69,):
            b.box((x,y+15,.5),(3.8,.22,.85),"SignBlack",.04)
            text(b,"18-36",(x,y+14.87,.26),.64,"WhitePaint")
            b.tube((x-1.3,y+15,0),(x-1.3,y+15,.22),.05,"GearSteel")
            b.tube((x+1.3,y+15,0),(x+1.3,y+15,.22),.05,"GearSteel")
    objects.append(mesh("Taxiway_Lights_Signs",b,collection))
    return objects


def terminal(collection):
    b = MeshBuffer(PALETTE)
    # Local frontage is toward -X; assembly origin is at (350, 0, 0).
    b.box((0,0,.30),(44,188,.60),"Concrete",.06)
    b.box((3,0,6.8),(34,178,12.8),"TerminalWall",.10)
    b.box((-17,0,6.0),(.22,174,10.8),"FacadeGlass")
    b.box((0,-89.1,6.4),(39,.20,11.7),"FacadeGlass")
    b.box((0,89.1,6.4),(39,.20,11.7),"FacadeGlass")
    # Slender posts, transoms, shade fins and stone plinth.
    for y in range(-87,88,3):
        b.box((-17.18,y,6.0),(.30,.10,11.4),"FrameMetal",.025)
    for z in (1.0,4.35,7.7,11.05):
        b.box((-17.2,0,z),(.30,174,.10),"FrameMetal")
    b.box((-17.3,0,.95),(.38,180,.75),"TerminalWall",.03)
    for y in range(-90,91,6):
        b.box((-18.3,y,6.9),(2.2,.13,12.4),"Airframe",.025)
    # A continuous roof skin beneath the raised standing seams keeps the silhouette
    # intact at a distance and avoids dark panel gaps between adjacent meshes.
    roof = []
    for i in range(23):
        x = -24 + i*2.2
        z = 13.95 + .88*math.sin(math.pi*i/22)
        roof.extend(((x,-95.5,z),(x,95.5,z),(x,-95.5,z-.29),(x,95.5,z-.29)))
        if 0 < i < 22 and i % 2 == 0:
            b.box((x,0,z+.037),(.08,190,.074),"Aluminium",.006)
    for i in range(22):
        a, c = i*4, (i+1)*4
        b.add(roof[a:c+4], [(0,4,5,1),(2,3,7,6),(0,2,6,4),(1,5,7,3)], "RoofMetal")
    b.add(roof[:4], [(0,1,3,2)], "RoofMetal")
    b.add(roof[-4:], [(0,2,3,1)], "RoofMetal")
    # Landside canopy and curb: detailed without enclosing unused interior volume.
    b.box((29,0,5.0),(20,179,.38),"Airframe",.05)
    for y in range(-84,85,12):
        b.tube((34,y,.3),(34,y,4.9),.17,"FrameMetal",sides=12)
    b.box((30,0,.15),(16,185,.3),"Concrete")
    # The public frontage needs visible entrances, not a blank service wall.
    b.box((20.065,0,3.0),(.09,172,5.2),"FacadeGlass")
    for y in range(-84,85,3):
        b.box((20.14,y,3.0),(.13,.075,5.3),"FrameMetal")
    for z in (.4,3.1,5.62):
        b.box((20.15,0,z),(.15,172,.085),"FrameMetal")
    for gate,y in enumerate((-60,-20,20,60),1):
        for side in (-1,1):
            b.box((20.24,y+side*1.2,1.85),(.07,2.32,2.9),"CockpitGlass")
            b.box((20.30,y+side*2.45,1.85),(.17,.11,3.1),"Aluminium")
            b.tube((20.36,y+side*.20,1.22),(20.36,y+side*.20,1.67),.022,"Aluminium",sides=8)
        b.box((20.30,y,3.42),(.18,5.1,.16),"Aluminium")
        b.box((35.8,y,4.05),(.17,6.1,.88),"Teal",.025)
        text(b,"DEPARTURES" if gate < 3 else "ARRIVALS",(35.90,y,3.83),.49,
             "WhitePaint",(math.pi/2,0,math.pi/2))
        for offset in (-1.2,-.6,0,.6,1.2):
            b.box((46,y+offset,.017),(12,.28,.018),"WhitePaint")
    b.box((38.12,0,.18),(.24,185,.36),"Concrete")
    for y in range(-84,85,6):
        b.tube((37.4,y,.30),(37.4,y,1.05),.085,"FrameMetal",sides=10)
        b.tube((37.4,y,.88),(37.4,y,.96),.09,"WhitePaint",sides=10)
    b.box((46,0,-.04),(16,220,.08),"Asphalt")
    for y in range(-100,101,8):
        b.box((46,y,.012),(.12,3.2,.02),"WhitePaint")
    # Roof plant, guards and ventilation louvers.
    for y in (-65,-35,0,35,65):
        b.box((8,y,15.2),(5.4,7,1.4),"FrameMetal",.10)
        for dy in (-2,0,2):
            b.tube((8,y+dy,15.90),(8,y+dy,15.96),.73,"Seal",sides=24)
    objects = [mesh("Terminal_Envelope_Roof_Facade",b,collection)]
    b = MeshBuffer(PALETTE)
    for gate,y in enumerate((-72,-24,24,72),1):
        # End stands bend toward the gate; bridge stays behind the aircraft nose.
        ty = y-6
        b.box((-31,ty,4.55),(28,2.8,2.7),"Airframe",.08)
        for side in (-1,1):
            b.box((-31,ty+side*1.42,4.65),(26,.045,1.70),"FacadeGlass")
            for x in range(-44,-18,2):
                b.box((x,ty+side*1.46,4.65),(.065,.10,1.94),"FrameMetal")
        b.tube((-39,ty,.1),(-39,ty,3.3),.24,"GearSteel",sides=16)
        for wx in (-39.4,-38.6):
            wheel(b,(wx,ty,.40),.40,.22,1)
        # Elbow cabin docks sideways onto the left passenger door. An axial
        # corridor would cut through the radome even if its end met the door X.
        b.box((-46,y-3.3,4.45),(2.8,5.6,2.5),"Airframe",.06)
        for side in (-1,1):
            b.box((-46+side*1.42,y-3.4,4.6),(.04,4.5,1.6),"FacadeGlass")
            for dy in (-5.2,-3.8,-2.4):
                b.box((-46+side*1.45,y+dy,4.6),(.07,.07,1.8),"FrameMetal")
        for dy in (-.75,-.60,-.45,-.30):
            b.box((-46,y+dy,4.42),(2.95,.13,2.50),"Rubber",.04)
        b.box((-19.52,ty,10.6),(.30,4.9,1.6),"Teal",.03)
        text(b,f"A{gate}",(-19.69,ty,10.12),1.03,"WhitePaint",(math.pi/2,0,-math.pi/2))
    # Brand panel on landside and airside, oriented toward viewers.
    b.box((-19.45,0,12.65),(.20,40,1.9),"Airframe",.025)
    text(b,"AURORA INTERNATIONAL",(-19.57,0,12.25),1.50,"Navy",(math.pi/2,0,-math.pi/2))
    b.box((20.13,0,10.9),(.24,36,2.8),"Teal",.035)
    text(b,"AURORA AIRPORT",(20.27,0,10.4),1.72,"WhitePaint",(math.pi/2,0,math.pi/2))
    objects.append(mesh("Terminal_JetBridges_Lettering",b,collection))
    return objects


def tower(collection):
    b = MeshBuffer(PALETTE)
    b.box((0,0,.25),(17,18,.5),"Concrete",.06)
    b.box((0,0,3),(13,14,5.5),"TerminalWall",.12)
    b.box((0,0,20),(5.8,6.2,34),"TerminalWall",.10)
    b.box((-2.96,0,21),(.10,1.8,33),"FacadeGlass")
    for z in range(6,35,4):
        b.box((0,0,z),(6.05,6.45,.16),"FrameMetal",.03)
    b.tube((0,0,35.8),(0,0,36.3),6.65,"FrameMetal",sides=8)
    b.tube((0,0,36.5),(0,0,40.8),5.1,"FacadeGlass",6.0,sides=8)
    for i in range(8):
        a = TAU*i/8
        b.tube((5.12*math.cos(a),5.12*math.sin(a),36.4),
               (6.02*math.cos(a),6.02*math.sin(a),40.85),.085,"FrameMetal",sides=8)
    b.tube((0,0,40.9),(0,0,41.35),6.85,"RoofMetal",6.5,sides=8)
    # Octagonal service balcony, handrails, roof antennas and rotating-beacon housing.
    for i in range(8):
        a,c = TAU*i/8,TAU*(i+1)/8
        for z in (36.72,37.32):
            b.tube((6.45*math.cos(a),6.45*math.sin(a),z),
                   (6.45*math.cos(c),6.45*math.sin(c),z),.036,"FrameMetal",sides=6)
        b.tube((6.45*math.cos(a),6.45*math.sin(a),36.1),
               (6.45*math.cos(a),6.45*math.sin(a),37.35),.035,"FrameMetal",sides=6)
    b.tube((0,0,41.2),(0,0,46),.07,"GearSteel",sides=10)
    b.box((0,0,43),(2.5,.28,.40),"Airframe",.06)
    b.ellipsoid((0,0,46),(.14,.14,.18),"NavRed",12,6)
    for x,y in ((-2,1.2),(2,-1.4)):
        b.tube((x,y,41.2),(x,y,43),.035,"GearSteel",sides=8)
    for y in range(-5,6,2):
        b.box((-6.56,y,2.5),(.10,1.3,1.8),"FacadeGlass")
    return [mesh("ControlTower",b,collection)]


def hangar(collection):
    b = MeshBuffer(PALETTE)
    b.box((0,0,-.07),(63,66,.14),"Concrete")
    for x in (-30,30):
        b.box((x,0,7.8),(.35,58,15.6),"TerminalWall")
        for y in range(-28,29,3):
            b.box((x,y,8),(.55,.11,16),"FrameMetal")
    b.box((0,29.3,7.8),(60,.35,15.6),"TerminalWall")
    for side in (-1,1):
        # Pitched roof made from an actual sloped panel.
        pts = [(0,-30,20),(side*31,-30,15.6),(side*31,31,15.6),(0,31,20),
               (0,-30,19.75),(side*31,-30,15.35),(side*31,31,15.35),(0,31,19.75)]
        b.add(pts,[(0,1,2,3),(7,6,5,4),(0,4,5,1),(1,5,6,2),(2,6,7,3),(3,7,4,0)],"RoofMetal")
        for y in range(-28,30,3):
            b.tube((0,y,19.65),(side*29.8,y,15.42),.12,"FrameMetal",sides=8)
            b.tube((0,y,15.2),(side*29.8,y,15.2),.10,"FrameMetal",sides=8)
    # Partly open sliding doors with visible frame and dark hangar floor behind them.
    b.box((0,0,.012),(58,56,.024),"Shoulder")
    for side in (-1,1):
        for i in range(3):
            x = side*(23.5+i*1.55)
            b.box((x,-29.7,7.1),(1.45,.28,14.2),"FrameMetal",.025)
            b.box((x,-29.87,9.8),(1.24,.025,1.4),"FacadeGlass")
    b.box((0,-30,15),(60,.55,1.05),"Teal",.04)
    text(b,"AURORA  /  ENGINEERING",(0,-30.32,14.72),.77,"WhitePaint")
    for x in range(-28,29,4):
        b.box((x,29.51,8),(.08,.04,15),"FrameMetal")
    return [mesh("MaintenanceHangar_OpenBay",b,collection)]


def service(collection):
    objects = []
    # Standalone tug, baggage train, mobile stairs and apron floodlight.
    b = MeshBuffer(PALETTE)
    b.box((0,0,.65),(2.35,4.4,1.0),"Teal",.12)
    b.box((0,.6,1.75),(1.95,1.8,1.7),"Airframe",.10)
    b.box((0,-.32,1.9),(1.72,.04,.94),"CockpitGlass",.03)
    for x in (-1.05,1.05):
        for y in (-1.35,1.4):
            wheel(b,(x,y,.42),.42,.24,1)
    for x in (-.8,.8):
        b.box((x,-2.22,.80),(.32,.03,.20),"NavWhite",.025)
    b.tube((0,2.05,.4),(0,3.7,.4),.065,"GearSteel",sides=10)
    objects.append(mesh("Service_Tug",b,collection))
    b = MeshBuffer(PALETTE)
    for i in range(3):
        y = i*3.8
        b.box((5,y,.54),(1.8,2.8,.20),"Aluminium",.04)
        b.box((5,y,1.01),(1.9,2.9,.76),"FrameMetal",.04)
        for x in (4.1,5.9):
            for wy in (y-.9,y+.9):
                wheel(b,(x,wy,.26),.26,.16,1)
        for k in range(5):
            b.box((4.45+(k%2)*.9,y-.8+(k//2)*.7,1.58),(.70,.58,.43),"Navy" if k%2 else "Teal",.05)
        b.tube((5,y+1.4,.4),(5,y+2.1,.4),.04,"GearSteel",sides=8)
    objects.append(mesh("Service_BaggageTrain",b,collection))
    b = MeshBuffer(PALETTE)
    for i in range(17):
        b.box((-6,-2.3+i*.28,.3+i*.20),(1.65,.30,.20),"Airframe",.015)
    for side in (-1,1):
        b.tube((-6+side*.86,-2.5,1.1),(-6+side*.86,2.4,4.55),.035,"GearSteel",sides=8)
        b.tube((-6+side*.86,-2.5,.3),(-6+side*.86,2.4,3.75),.06,"FrameMetal",sides=8)
        for i in range(0,17,3):
            b.tube((-6+side*.86,-2.3+i*.28,.3+i*.20),
                   (-6+side*.86,-2.3+i*.28,1.15+i*.20),.026,"GearSteel",sides=6)
        for y in (-1.7,1.8):
            wheel(b,(-6+side*.8,y,.28),.28,.18,1)
    b.box((-6,2.8,3.5),(1.7,1.4,.17),"Airframe",.03)
    objects.append(mesh("Service_MobileStairs",b,collection))
    b = MeshBuffer(PALETTE)
    b.box((12,0,.3),(1.8,1.8,.6),"Concrete",.07)
    b.tube((12,0,.5),(12,0,24),.22,"GearSteel",.14,sides=12)
    b.box((12,0,23.8),(7,.26,.25),"FrameMetal",.04)
    for x in (9,10.5,12,13.5,15):
        b.box((x,-.08,23.55),(1.1,.45,.65),"FrameMetal",.04)
        b.box((x,-.32,23.50),(.96,.025,.50),"NavWhite",.015)
    objects.append(mesh("Service_ApronFloodlight",b,collection))
    return objects


def facilities(collection):
    pavement = MeshBuffer(PALETTE)
    props = MeshBuffer(PALETTE)
    markings = MeshBuffer(PALETTE)

    def slab(x0, x1, y0, y1, material):
        pavement.box(((x0+x1)/2, (y0+y1)/2, -.065), (x1-x0, y1-y0, .13), material)

    def sidewalk(x0, x1, y0, y1):
        # A continuous curb reaches through the grading gap below the pavement.
        pavement.box(((x0+x1)/2, (y0+y1)/2, -.27), (x1-x0, y1-y0, .78), "Concrete")

    # Public access meets the existing curb road. Parking aisles reach both lots.
    slab(404, 612, -7, 7, "Asphalt")
    slab(418, 434, -111, -7, "Asphalt")
    slab(418, 434, 7, 111, "Asphalt")
    for sign in (-1, 1):
        lo, hi = sorted((sign*14, sign*111))
        slab(434, 567, lo, hi, "Asphalt")
        lo, hi = sorted((sign*7, sign*111))
        sidewalk(404, 418, lo, hi)
        lo, hi = sorted((sign*7, sign*14))
        sidewalk(434, 567, lo, hi)
        for offset in (22, 47, 72, 97):
            y = sign*offset
            for x in range(455, 559, 4):
                line(markings, [(x,y-2.65,0),(x,y+2.65,0)], .085, "WhitePaint", .025)
            line(markings, [(454,y+2.65,0),(560,y+2.65,0)], .095, "WhitePaint", .026)
        for y in (sign*29, sign*103):
            props.box((446,y,.13),(9,5,.26),"Concrete",.07)
            props.box((446,y,.25),(7.9,4,.15),"Grass",.07)
        for y in (sign*23, sign*61, sign*99):
            props.tube((438,y,.05),(438,y,8.8),.115,"GearSteel",.085,sides=10)
            for side in (-1,1):
                props.box((438+side*.52,y,8.76),(1.1,.44,.21),"FrameMetal",.03)
                props.box((438+side*.83,y,8.62),(.45,.37,.07),"NavWhite",.02)
        # Curbside shuttle shelters on the walkway between the terminal and parking.
        for y in (sign*32, sign*75):
            props.box((413,y,3.15),(5.8,10.5,.31),"Teal",.055)
            props.box((415.4,y,1.9),(.14,9.7,2.3),"FacadeGlass",.025)
            for dy in (-4.6,4.6):
                props.box((410.9,y+dy,1.56),(.18,.18,3.12),"FrameMetal",.035)
            props.box((414.65,y,.53),(.60,7.8,.22),"Airframe",.045)
    # Continue the island road markings as the two lanes widen into the forecourt.
    for side in (-1, 1):
        line(markings, [(601.5, side*5.54, 0), (574, side*6.65, 0),
                        (435, side*6.65, 0)], .146, "WhitePaint", .028)
    for x in range(437, 600, 9):
        line(markings, [(x,0,0),(x+3,0,0)], .154, "YellowPaint", .030)
    for y in range(-4,5):
        line(markings, [(409,y,0),(416,y,0)], .38, "WhitePaint", .029)
    for y, word in ((-73,"P 1"),(72,"P 2")):
        props.box((441,y,2.14),(.28,6,1.55),"Teal",.08)
        props.tube((441,y-2,.02),(441,y-2,1.6),.12,"FrameMetal",sides=10)
        props.tube((441,y+2,.02),(441,y+2,1.6),.12,"FrameMetal",sides=10)
        text(props,word,(441.16,y,1.82),.80,"WhitePaint",(math.pi/2,0,math.pi/2))
    sign_y = -29
    props.box((581,sign_y,.125),(3.6,27,1.35),"Concrete",.12)
    props.box((581,sign_y,2.5),(1.0,23,4.1),"Navy",.12)
    props.box((580.47,sign_y,3.6),(.14,21,.30),"Teal",.025)
    text(props,"AURORA AIRPORT",(581.54,sign_y,2.06),1.12,"WhitePaint",(math.pi/2,0,math.pi/2))

    # Airside fire station and cargo hardstand keep service vehicles off the passenger apron.
    slab(161, 326, -247, -228, "Asphalt")
    slab(240, 326, -327, -247, "Concrete")
    slab(301, 419, 213, 282, "Concrete")
    slab(313, 419, 282, 328, "Asphalt")
    for cx,cy,w,d,h,word in ((296,-300,50,42,8.4,"FIRE & RESCUE"),(384,290,60,48,10.5,"AURORA CARGO")):
        props.box((cx,cy,h*.5),(w,d,h),"TerminalWall",.08)
        props.box((cx,cy,h+.25),(w+2,d+2,.60),"RoofMetal",.10)
        props.box((cx,cy+d/2+.12,h-.9),(w+.6,.26,1.15),"RedPaint" if cy<0 else "Teal",.025)
        text(props,word,(cx,cy+d/2+.27,h-1.22),.73,"WhitePaint",(math.pi/2,0,math.pi))
        for dx in (-w*.28,0,w*.28):
            props.box((cx+dx,cy+d/2+.06,2.75),(w*.22,.15,5.3),"SignBlack",.09)
            for z in (1,2,3,4,5):
                props.box((cx+dx,cy+d/2+.16,z),(w*.21,.08,.055),"GearSteel")
            for x in (cx+dx-w*.12,cx+dx+w*.12):
                line(markings, [(x,cy+d/2+1,0),(x,cy+d/2+12,0)], .19, "YellowPaint", .03)
    # Wind indicators outside the runway shoulders and a segmented perimeter fence.
    for y in (-910, 905):
        x = -68
        props.box((x,y,.11),(2.2,2.2,.22),"Concrete")
        props.tube((x,y,.08),(x,y,7.0),.095,"GearSteel",sides=12)
        for i in range(6):
            a = (x+i*.54,y,6.9-i*.12)
            b = (x+(i+1)*.54,y,6.9-(i+1)*.12)
            props.tube(a,b,.42-i*.047,"RedPaint" if i%2==0 else "WhitePaint",.42-(i+1)*.047,sides=14)

    fence = MeshBuffer(PALETTE)
    for a,b in [((-96,-1170),(-96,1170)),((-96,-1170),(108,-1170)),
                ((-96,1170),(108,1170)),((423,-349),(423,-140)),
                ((423,140),(423,350))]:
        count = math.ceil(math.dist(a,b)/12)
        for i in range(count+1):
            u = i/count
            x,y = (a[j]+(b[j]-a[j])*u for j in range(2))
            fence.box((x,y,1.27),(.12,.12,2.54),"GearSteel",.015)
            if i==count:
                continue
            nx,ny = (a[j]+(b[j]-a[j])*(i+1)/count for j in range(2))
            for z in (.31,1.28,2.31):
                fence.tube((x,y,z),(nx,ny,z),.025,"FrameMetal",sides=6)
            if x > 400:
                for j in range(1,12):
                    u = j/12
                    px,py = x+(nx-x)*u,y+(ny-y)*u
                    fence.tube((px,py,.30),(px,py,2.30),.012,"FrameMetal",sides=5)
    return [mesh("Airport_Landside_and_Service_Pavement",pavement,collection),
            mesh("Airport_Parking_and_Service_Markings",markings,collection),
            mesh("Airport_Parking_Shuttle_Cargo_and_Rescue",props,collection),
            mesh("Airport_Perimeter_Fence",fence,collection)]
