"""Build the road, marine and air traffic fleet with Blender (no external assets)."""
import argparse
import json
import math
import sys
from pathlib import Path

import bpy
from mathutils import Vector

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.dont_write_bytecode = True
sys.path.insert(0, str(HERE))
from aurora_geometry import MeshBuffer, material

OUT = ROOT / "Assets/03_Xe/Resources/AuroraTraffic"
ART = ROOT / "Art/AuroraIsland"
SOURCE = ART / "Aurora-Traffic.blend"
PREVIEW = ART / "Preview/10-Phuong-Tien-Giao-Thong.png"
CATALOG = ART / "Traffic-Catalog.json"

COLORS = {
    "enamel": ("20596C", .27, .34), "pearl": ("E8ECE4", .30, .20),
    "coral": ("C64F3B", .27, .30), "ochre": ("E6AC3F", .30, .26),
    "sea": ("248C82", .27, .28), "navy": ("284367", .31, .30),
    "glass": ("385668", .18, .32), "glassLight": ("698796", .20, .3),
    "trim": ("273038", .50, .12), "rubber": ("202328", .82, 0),
    "alloy": ("A4B2B8", .32, .66), "steel": ("6C797B", .45, .5),
    "wood": ("A5764E", .70, 0), "skin": ("C59878", .68, 0),
    "jeans": ("435872", .85, 0), "shirt": ("CB8359", .78, 0),
    "lamp": ("FFF1CA", .20, .1), "red": ("C74440", .25, .2),
    "blue": ("448ECA", .23, .2), "orange": ("EFA454", .26, .2),
}
PALETTE = {}


def shell(m, rows, finish):
    """Closed transverse sections, each defined nose to tail in Blender +Y."""
    n = len(rows[0])
    verts = [p for row in rows for p in row]
    faces = [tuple(range(n)), tuple(reversed(range(len(verts) - n, len(verts))))]
    for k in range(len(rows) - 1):
        a = k * n
        faces.extend((a + j, a + n + j, a + n + (j + 1) % n, a + (j + 1) % n)
                     for j in range(n))
    m.add(verts, faces, finish)


def chassis(m, length, width, height, radius, axles, finish):
    end = length / 2
    stations = {-end, -end + .12, -end + .31, end - .27, end - .11, end}
    for axle in axles:
        stations.update(axle + math.cos(i * math.pi / 12) * (radius + .08) for i in range(13))
    rows = []
    for y in sorted(stations):
        proximity = max(0, min(1, (end - abs(y)) / .3))
        w = width / 2 - (1 - proximity) * .14
        lower = .22
        for axle in axles:
            offset = abs(y - axle)
            if offset <= radius + .081:
                lower = max(lower, radius + math.sqrt(max(0, (radius + .08) ** 2 - offset ** 2)))
        top = height - (1 - proximity) * .09
        rows.append([(-w + .07, y, lower), (w - .07, y, lower),
                     (w, y, lower + .025), (w, y, top - .075),
                     (w - .08, y, top), (-w + .08, y, top),
                     (-w, y, top - .075), (-w, y, lower + .025)])
    shell(m, rows, finish)


def cabin(m, width, front, back, z, rise, front_slope, back_slope, finish, panes=2):
    w = width / 2
    top = z + rise
    rw = w - min(.18, width * .085)
    nf, nb = front + front_slope, back - back_slope
    # Cross section follows sill and roof with a solid panoramic windscreen at each end.
    shell(m, [[(-w, front, z), (w, front, z), (rw, nf, top), (-rw, nf, top)],
              [(-w, back, z), (w, back, z), (rw, nb, top), (-rw, nb, top)]], "glass")
    m.box((0, (nf + nb) / 2, top), (2 * rw + .04, nb - nf + .10, .075), finish, .035)
    for side in (-1, 1):
        for y, yt in [(front, nf), (back, nb)]:
            m.tube((side * w, y, z), (side * rw, yt, top), .046, finish, sides=8)
        for i in range(1, panes):
            t = i / panes
            m.tube((side * w, front + (back - front) * t, z),
                   (side * rw, nf + (nb - nf) * t, top), .032, "trim", sides=8)
        m.box((side * w, (front + back) / 2, z), (.042, back - front, .048), "alloy", .015)


def label(m, words, pos, size, paint, yaw=0):
    lettering = MeshBuffer(PALETTE)
    lettering.text(words, (0, 0, 0), size, paint)
    cs, sn = math.cos(yaw), math.sin(yaw)
    vertices = [(pos[0] + cs*x - sn*y, pos[1] + sn*x + cs*y, pos[2] + z)
                for x,y,z in lettering.vertices]
    m.add(vertices, lettering.faces, paint)


class Asset:
    def __init__(self, name):
        self.name = name
        self.collection = bpy.data.collections.new(name)
        bpy.context.scene.collection.children.link(self.collection)
        self.root = bpy.data.objects.new(name, None)
        self.collection.objects.link(self.root)
        self.body = MeshBuffer(PALETTE)

    def part(self, geometry, name, pivot):
        obj = geometry.finish(name, self.collection)
        obj.parent = self.root
        obj.location = pivot
        return obj

    def wheel(self, tag, x, y, radius, thickness, spoked=False):
        m = MeshBuffer(PALETTE)
        if spoked:
            steps = 24
            rows = []
            for i in range(steps):
                a = math.tau * i / steps
                rows.append([(math.sin(math.tau*j/8) * thickness/2,
                              math.sin(a)*(radius - thickness/2 + math.cos(math.tau*j/8)*thickness/2),
                              math.cos(a)*(radius - thickness/2 + math.cos(math.tau*j/8)*thickness/2))
                             for j in range(8)])
            faces = [(8*i+j, 8*((i+1)%steps)+j, 8*((i+1)%steps)+(j+1)%8, 8*i+(j+1)%8)
                     for i in range(steps) for j in range(8)]
            m.add([p for row in rows for p in row], faces, "rubber", True)
            for i in range(12):
                a = math.tau*i/12
                m.tube((0,0,0), (0, math.sin(a)*(radius-.02), math.cos(a)*(radius-.02)),
                       .008, "alloy", sides=5)
            m.tube((-thickness*.7,0,0),(thickness*.7,0,0),.045,"steel")
        else:
            t = thickness/2
            for a,b,ra,rb in [(-t,-t*.75,radius*.91,radius),(-t*.75,t*.75,radius,radius),
                                (t*.75,t,radius,radius*.91)]:
                m.tube((a,0,0),(b,0,0),ra,"rubber",end_radius=rb,sides=24,cap=False)
            for side in (-1,1):
                face = side*t
                m.tube((face-side*.012,0,0),(face,0,0),radius*.91,"rubber",sides=24)
                m.tube((face,0,0),(face+side*.01,0,0),radius*.64,"alloy",sides=20)
                m.tube((face+side*.01,0,0),(face+side*.013,0,0),radius*.52,"trim",sides=20)
                for i in range(5):
                    a = math.tau*i/5
                    m.tube((face+side*.018,0,0),
                           (face+side*.016,radius*.55*math.sin(a),radius*.55*math.cos(a)),
                           radius*.074,"alloy",sides=5)
                m.tube((face,0,0),(face+side*.031,0,0),radius*.18,"alloy",sides=12)
        self.part(m, "Wheel_" + self.name + "_" + tag, (x,y,radius))

    def export(self):
        self.part(self.body, "Body_" + self.name, (0,0,0))
        bpy.ops.object.select_all(action="DESELECT")
        for obj in self.collection.objects:
            obj.select_set(True)
        bpy.context.view_layer.objects.active = self.root
        bpy.ops.export_scene.fbx(filepath=str(OUT/(self.name+".fbx")), use_selection=True,
                                 object_types={"MESH","EMPTY"}, axis_forward="-Z", axis_up="Y",
                                 apply_scale_options="FBX_SCALE_UNITS", bake_anim=False)
        return self.root


def lights(m, width, length, height):
    for side in (-1,1):
        for y,paint in [(-length/2 - .012,"lamp"),(length/2 + .012,"red")]:
            m.box((side*(width*.32),y,height), (width*.17,.055,.105), paint, .023)
        m.box((side*width*.425,-length/2-.014,height),(.054,.048,.082),"orange",.015)
    m.box((0,-length/2-.026,height-.20),(width*.47,.054,.13),"trim",.025)
    m.box((0,length/2+.025,height-.17),(.34,.038,.11),"pearl",.015)


def stripe(m, x, front, back, z, height, paint):
    for side in (-1,1):
        m.box((side*x,(front+back)/2,z),(.026,back-front,height),paint,min(.018,height*.15))


def axles(a, width, positions, radius):
    for i,y in enumerate(positions):
        tag = ["F","R","T"][i]
        for side,c in [(-1,"L"),(1,"R")]:
            a.wheel(tag+c, side*(width/2-.10), y, radius, .23 if radius<.4 else .29)


def passenger(name, paint):
    a = Asset(name)
    m = a.body
    suv = name == "Suv"
    length, width = (4.82,1.94) if suv else (4.48,1.83)
    r, shoulder = (.37,1.07) if suv else (.315,.92)
    ys = [-length*.30,length*.30]
    chassis(m,length,width,shoulder,r,ys,paint)
    cabin(m,width-.16,-length*.30,length*(.42 if suv else .35),shoulder,
          .63 if suv else .53,.68,.24 if suv else .65,paint,3 if suv else 2)
    for side in (-1,1):
        for y in (-.27,.74):
            m.box((side*width*.50,y,shoulder-.15),(.030,.16,.037),"alloy",.01)
        m.box((side*(width/2+.045),-.80,shoulder+.13),(.19,.20,.105),paint,.047)
        m.box((side*width*.485,.06,.30),(.08,length*.38,.12),"trim",.03)
        if suv:
            m.tube((side*.63,-.59,1.79),(side*.63,1.68,1.79),.033,"alloy")
    if name == "Taxi":
        m.box((0,.08,1.54),(.48,.25,.19),"ochre",.05)
        label(m,"TAXI",(0,-.049,1.51),.132,"trim")
        stripe(m,width/2,-.88,.89,.7,.11,"trim")
    if name == "PoliceCar":
        stripe(m,width/2,-.86,.91,.72,.17,"pearl")
        for side in (-1,1):
            label(m,"POLICE",(side*(width/2+.017),.03,.677),.138,"navy",side*math.pi/2)
        m.box((0,.13,1.52),(.96,.20,.058),"trim",.021)
        for s,col in [(-1,"red"),(1,"blue")]:
            m.box((s*.24,.13,1.578),(.46,.19,.088),col,.035)
    lights(m,width,length,shoulder-.225)
    axles(a,width,ys,r)
    return a


def commercial(name):
    a = Asset(name)
    m = a.body
    bus = name == "Bus"
    heavy = name in ("Truck","FireEngine")
    length,width,r,shoulder = ((10.6,2.48,.48,1.31) if bus else
                               (8.4,2.44,.46,1.28) if heavy else (5.38,2.05,.34,1.01))
    ys = [-length*(.32 if bus else .33),length*.32]
    front,back = -length*.5,length*.5
    paint = {"Bus":"sea","Truck":"ochre","FireEngine":"red","DeliveryVan":"enamel","Ambulance":"pearl"}[name]
    chassis(m,length,width,shoulder,r,ys,paint)
    axles(a,width,ys,r)
    if bus:
        cabin(m,width-.06,front+.06,back-.08,shoulder,1.56,.27,.15,"pearl",10)
        m.box((0,.0,2.99),(1.70,3.60,.23),"alloy",.09)
        m.box((0,front+.204,2.57),(1.98,.16,.32),"trim",.045)
        label(m,"01   AURORA",(0,front+.119,2.48),.22,"ochre")
        stripe(m,width/2,front+.22,back-.22,1.07,.15,"pearl")
        for y in (front+.86,1.38):
            for dy in (-.26,.26):
                m.box((width/2+.006,y+dy,1.56),(.04,.48,1.90),"trim",.034)
                m.box((width/2+.031,y+dy,1.76),(.022,.38,1.32),"glassLight",.032)
                m.box((width/2+.034,y+dy,.85),(.02,.38,.13),"ochre",.012)
        label(m,"AURORA  •  TRANSIT",(-width/2-.020,.1,.99),.18,"trim",-math.pi/2)
    elif heavy:
        split = front+2.28
        cabin(m,width-.14,front+.06,split,shoulder,1.40,.36,.04,paint,2)
        if name == "Truck":
            m.box((0,(split+back)/2,2.16),(width-.02, back-split-.14,2.43),"pearl",.068)
            for i in range(15):
                y = split + .22 + i*(back-split-.48)/14
                stripe(m,width/2-.007,y,y+.035,2.16,2.26,"alloy")
            stripe(m,width/2,split+.08,back-.1,1.08,.12,"ochre")
        else:
            m.box((0,(split+back)/2,1.64),(width-.05,back-split-.13,1.39),"red",.06)
            for i in range(4):
                y = split+.18+(i+.5)*(back-split-.46)/4
                for s in (-1,1):
                    m.box((s*(width/2-.011),y,1.68),(.035,1.23,.90),"alloy",.025)
                    for j in range(5):
                        m.box((s*(width/2+.009),y,1.38+j*.14),(.02,1.16,.018),"steel")
            for s in (-1,1):
                m.box((s*.37,.13,2.88),(.078,length-.84,.11),"alloy",.025)
            for k in range(25):
                m.box((0,front+.52+k*.302,2.89),(.78,.035,.055),"steel",.012)
            for s in (-1,1):
                m.box((s*.85,front+.91,2.83),(.34,.20,.16),"blue",.04)
    else:
        split = front+1.89
        cabin(m,width-.12,front+.34,split,shoulder,1.21,.59,.04,paint,1)
        m.box((0,(split+back)/2,1.67),(width-.035,back-split-.09,1.46),paint,.09)
        stripe(m,width/2-.016,split+.10,back-.16,1.33,.15,"orange" if name=="Ambulance" else "sea")
        for s in (-1,1):
            if name=="Ambulance":
                m.box((s*(width/2-.004),.58,1.81),(.035,.59,.19),"red")
                m.box((s*(width/2-.001),.58,1.81),(.04,.19,.58),"red")
                m.box((s*.55,split+.20,2.47),(.48,.23,.12),"blue",.035)
            else:
                label(m,"BAY POST",(s*width/2,.69,1.70),.29,"pearl",s*math.pi/2)
    lights(m,width,length,shoulder-.24)
    for s in (-1,1):
        m.box((s*(width/2+.10),front+.68,shoulder+.63),(.16,.21,.28),"trim",.035)
    return a


def rider(m, seat_z, lean, handlebars, pedals, coat):
    """Seated rider with bent elbows/knees and open-face helmet."""
    hip = Vector((0,.14,seat_z+.10))
    shoulder = hip + Vector((0,-lean,.47))
    m.loft([(0,hip.y,hip.z-.065,.155,.13),
            (0,hip.y,hip.z+.08,.16,.15),
            (0,shoulder.y,shoulder.z-.10,.205,.145),
            (0,shoulder.y,shoulder.z,.16,.11)],coat,sides=12)
    neck = shoulder + Vector((0,-.04,.09))
    m.tube(shoulder,neck,.062,"skin")
    m.ellipsoid((0,neck.y-.015,neck.z+.08),(.108,.12,.14),"skin")
    m.ellipsoid((0,neck.y+.008,neck.z+.15),(.124,.139,.113),"pearl")
    m.box((0,neck.y-.132,neck.z+.12),(.195,.041,.042),"trim",.015)
    for s in (-1,1):
        hip_side=(s*.094,hip.y,hip.z)
        foot=(s*.142,pedals[0]+s*.095,pedals[1])
        knee=(s*.15,foot[1]-.17,(foot[2]+hip.z)*.5+.10)
        m.tube(hip_side,knee,.086,"jeans",.067)
        m.tube(knee,foot,.066,"jeans",.041)
        m.ellipsoid((foot[0],foot[1]-.060,foot[2]),(.058,.135,.059),"trim",12,6)
        upper=(s*.168,shoulder.y,shoulder.z-.045)
        elbow=(s*.22,(shoulder.y+handlebars[0])*.5+.03,shoulder.z-.22)
        hand=(s*.25,handlebars[0],handlebars[1])
        m.tube(upper,elbow,.064,coat,.047)
        m.tube(elbow,hand,.044,"skin",.03)
        m.ellipsoid(hand,(.046,.059,.038),"skin",12,6)


def two_wheeler(name):
    a = Asset(name)
    m = a.body
    bicycle = name=="Bicycle"
    scooter = name=="Scooter"
    r = .335 if bicycle else .225 if scooter else .302
    wheelbase = 1.10 if bicycle else 1.33 if scooter else 1.44
    front,back = -wheelbase/2,wheelbase/2
    for tag,y in [("F",front),("R",back)]:
        a.wheel(tag,0,y,r,.046 if bicycle else .126 if scooter else .15,bicycle)
    if bicycle:
        crank = (0,.04,.32)
        stem = (0,-.37,.88)
        seat = (0,.19,.88)
        for a0,b0 in [(stem,crank),(crank,seat),(seat,stem),(seat,(0,back,r)),(crank,(0,back,r))]:
            m.tube(a0,b0,.021,"ochre")
        m.tube(crank,(0,.04,.48),.012,"steel")
        for s in (-1,1):
            m.tube((s*.052,front,r),stem,.016,"ochre")
        grip = (front+.045,1.00)
        m.tube(stem,(0,*grip),.024,"alloy")
        m.box((0,.19,.909),(.19,.27,.069),"trim",.03)
        rider(m,.92,.24,grip,(.04,.32),"sea")
    else:
        seat_z=.78 if scooter else .81
        grip = (front+.12,1.04)
        paint = "coral" if scooter else "navy"
        rear = (0,back-.12,.55)
        m.ellipsoid(rear,(.198,.366,.187),paint)
        m.box((0,.19,seat_z),(.35,.65,.11),"trim",.048)
        for s in (-1,1):
            m.tube((s*.076,front,r),(s*.09,front+.15,.89),.029,"alloy")
            m.tube((s*.095,back,r),(s*.11,.075,.44),.036,"steel")
            m.tube((s*.13,back-.06,r+.025),(s*.14,.28,.67),.029,"alloy")
        if scooter:
            m.box((0,-.05,.30),(.36,.57,.085),paint,.037)
            m.tube((0,-.31,.31),(0,front+.09,.88),.068,paint,.12)
        else:
            m.ellipsoid((0,-.18,.73),(.193,.283,.165),paint)
            m.ellipsoid((0,-.01,.48),(.17,.22,.16),"steel",12,6)
            for i in range(5):
                m.box((0,-.03,.41+i*.035),(.35,.22,.018),"trim",.006)
            m.tube((.162,.02,.38),(.18,back+.16,.48),.045,"alloy",.065)
        m.tube((0,front+.12,.84),(0,*grip),.036,"steel")
        m.ellipsoid((0,front+.046,.92),(.093,.06,.080),"lamp",12,6)
        m.box((0,back+.115,.63),(.13,.039,.065),"red",.013)
        rider(m,seat_z,.115 if scooter else .22,grip,(-.14,.37),"shirt" if scooter else "jeans")
    m.tube((-.28,*grip),(.28,*grip),.018,"trim")
    return a


def boat(name):
    a = Asset(name)
    m = a.body
    ferry = name=="Ferry"
    length,beam,depth = (16,4.6,.75) if ferry else (9,3.3,.56)
    deck=.81 if ferry else .72
    rows = []
    for y,k in [(-.50,.045),(-.445,.47),(-.34,.82),(-.18,.995),(.31,1),(.46,.92),(.5,.82)]:
        w=beam*.5*k
        sheer = deck + max(0,(-y-.18)*.94)
        rows.append([(-w*.40,y*length,-depth), (w*.40,y*length,-depth),
                     (w*.86,y*length,-depth*.43),(w,y*length,sheer),
                     (-w,y*length,sheer),(-w*.86,y*length,-depth*.43)])
    shell(m,rows,"navy" if ferry else "sea")
    for s in (-1,1):
        for i in range(len(rows)-1):
            p=rows[i][3 if s==1 else 4]
            q=rows[i+1][3 if s==1 else 4]
            m.tube(p,q,.058,"pearl",sides=8)
            m.tube((p[0]*.982,p[1],p[2]-.17),(q[0]*.982,q[1],q[2]-.17),.052,"orange",sides=8)
        rail_w = beam*(.44 if ferry else .40)
        low_y, high_y = (-length*.28,length*.40)
        for i in range(12):
            y=low_y+(high_y-low_y)*i/11
            m.tube((s*rail_w,y,deck),(s*rail_w,y,deck+.73),.023,"alloy",sides=6)
        for h in (.40,.73):
            m.tube((s*rail_w,low_y,deck+h),(s*rail_w,high_y,deck+h),.029,"alloy",sides=8)
    if ferry:
        m.box((0,.38,deck+.59),(3.86,9.70,1.18),"pearl",.12)
        cabin(m,3.77,-4.45,5.05,deck+1.17,1.02,.61,.22,"pearl",10)
        m.box((0,1.94,3.14),(2.35,3.0,.24),"sea",.09)
        cabin(m,2.53,-3.76,-.97,3.055,.93,.49,.24,"sea",3)
        m.tube((0,-.94,3.50),(0,-.94,5.53),.065,"alloy",.038)
        m.tube((-.65,-.94,4.88),(.65,-.94,4.88),.042,"alloy")
        for s in (-1,1):
            label(m,"AURORA FERRY",(s*1.941,.42,1.22),.38,"navy",s*math.pi/2)
            for y in (-3.1,2.8):
                m.ellipsoid((s*2.24,y,.53),(.135,.22,.37),"rubber")
    else:
        m.box((0,-1.38,1.29),(2.23,2.63,1.16),"pearl",.09)
        cabin(m,2.2,-2.62,-.06,1.86,.77,.32,.10,"coral",3)
        for y in (.89,1.65,2.41):
            m.box((.44,y,.99),(.83,.62,.48),"wood",.035)
            m.box((.44,y,1.25),(.87,.64,.064),"ochre",.022)
        for s in (-1,1):
            m.tube((s*1.13,2.65,deck),(s*.75,1.95,3.42),.065,"ochre")
        m.tube((-.80,1.95,3.42),(.80,1.95,3.42),.069,"ochre")
        m.tube((0,1.95,3.42),(0,3.23,1.52),.019,"steel")
    return a


def helicopter():
    a = Asset("Helicopter")
    m = a.body
    rows = []
    for y,rx,rz,z in [(-3.22,.12,.16,1.26),(-2.98,.65,.56,1.44),(-2.18,.99,.82,1.59),
                        (-1,1.08,.91,1.64),(.79,1.03,.82,1.63),(1.52,.80,.62,1.61),
                        (2.13,.36,.37,1.73),(6.0,.13,.18,2.06)]:
        rows.append([(rx*math.cos(j*math.tau/16),y,z+rz*math.sin(j*math.tau/16)) for j in range(16)])
    shell(m,rows,"sea")
    # Wrap front windscreen around the nose in four panels.
    for k in range(3):
        for j in (0,1,2,3,4,5,6,7):
            p=[rows[k][j],rows[k+1][j],rows[k+1][j+1],rows[k][j+1]]
            center=sum((Vector(v) for v in p),Vector())/4
            inset=[]
            for v in p:
                v=center.lerp(Vector(v),.93)
                v.x*=1.017
                v.z=.025+v.z
                inset.append(tuple(v))
            m.add(inset,[(0,1,2,3)],"glassLight" if j<4 else "glass")
    for s in (-1,1):
        m.tube((s*.73,-1.24,1.0),(s*1.15,-1.24,.21),.068,"alloy")
        m.tube((s*.72,.91,.98),(s*1.15,.91,.21),.068,"alloy")
        m.tube((s*1.15,-2.1,.17),(s*1.15,1.77,.17),.075,"trim")
        m.tube((s*1.15,-2.1,.17),(s*1.15,-2.44,.34),.075,"trim",.059)
        m.box((s*1.005,.14,1.67),(.055,1.09,.63),"glass",.05)
    m.ellipsoid((0,-.08,2.37),(.69,1.08,.42),"pearl")
    m.tube((0,-.36,2.53),(0,-.36,3.08),.115,"steel")
    m.tube((0,5.78,1.98),(0,6.01,3.14),.17,"sea",.09)
    m.box((0,4.80,2.02),(2.46,.48,.09),"pearl",.038)
    for tail in (False,True):
        rotor=MeshBuffer(PALETTE)
        radius=.73 if tail else 4.88
        for k in range(3 if tail else 4):
            ang=k*math.tau/(3 if tail else 4)
            cs,sn=math.cos(ang),math.sin(ang)
            def blade(u,v,z):
                return (z,cs*u-sn*v,sn*u+cs*v) if tail else (cs*u-sn*v,sn*u+cs*v,z)
            for lo,hi,paint in [(.07,.92,"trim"),(.92,1,"ochre")]:
                w=.075 if tail else .15
                face=[blade(radius*lo,-w,.005),blade(radius*hi,-w*.73,.005),
                      blade(radius*hi,w*.53,.005),blade(radius*lo,w,.005)]
                rotor.add(face,[(0,1,2,3),(3,2,1,0)],paint)
        rotor.ellipsoid((0,0,0),(.085,.09,.09) if tail else (.22,.22,.11),"alloy")
        a.part(rotor,"TailRotor" if tail else "MainRotor",(.205,5.98,2.84) if tail else (0,-.36,3.08))
    return a


def _asset_metrics(asset, category):
    meshes = [o for o in asset.collection.objects if o.type == "MESH"]
    verts, tris = [], 0
    for m in meshes:
        m.data.calc_loop_triangles()
        tris += len(m.data.loop_triangles)
        for v in m.data.vertices:
            verts.append(m.matrix_local @ v.co)
    xs = [v.x for v in verts]
    ys = [v.y for v in verts]
    zs = [v.z for v in verts]
    dims = [round(max(xs) - min(xs), 3), round(max(ys) - min(ys), 3), round(max(zs) - min(zs), 3)]
    moving = sorted(
        o.name for o in asset.collection.objects
        if o.name.startswith("Wheel_") or o.name in ("MainRotor", "TailRotor")
    )
    return {
        "id": asset.name,
        "category": category,
        "file": f"Assets/03_Xe/Resources/AuroraTraffic/{asset.name}.fbx",
        "dimensions_m": dims,
        "min_z_m": round(min(zs), 3),
        "vertices": len(verts),
        "triangles": tris,
        "moving_parts": moving,
    }


def _studio_material(name, hex_rgb, roughness=0.55, metallic=0.0):
    return material(name, hex_rgb, roughness, metallic)


def _look_at(obj, target):
    direction = Vector(target) - obj.location
    obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


def build_showcase_scene(assets_by_id, samples):
    scene = bpy.data.scenes.new("01 • Đội phương tiện Aurora")
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1600
    scene.render.resolution_y = 960
    scene.render.resolution_percentage = 100
    if hasattr(scene, "eevee"):
        scene.eevee.taa_render_samples = max(16, min(64, samples))
    scene.view_settings.view_transform = "AgX" if "AgX" in bpy.types.ColorManagedViewSettings.bl_rna.properties["view_transform"].enum_items else "Filmic"
    scene.view_settings.exposure = 0.15

    world = bpy.data.worlds.new("FleetShowcaseWorld")
    scene.world = world
    bg_tree = getattr(world, "node_tree", None)
    if bg_tree and bg_tree.nodes.get("Background"):
        bg = bg_tree.nodes["Background"]
        bg.inputs[0].default_value = (0.76, 0.83, 0.89, 1.0)
        bg.inputs[1].default_value = 0.85

    plinth_mat = _studio_material("Showcase Plinth", "D4CFC7", 0.62, 0.0)
    trim_mat = _studio_material("Showcase Trim", "9FA7AD", 0.42, 0.08)
    water_mat = _studio_material("Showcase BayWater", "2B6E82", 0.22, 0.10)
    pad_mat = _studio_material("Showcase Helipad", "566068", 0.58, 0.05)

    stage = MeshBuffer({"plinth": plinth_mat, "trim": trim_mat, "water": water_mat, "pad": pad_mat})
    stage.box((0.0, 5.5, -0.25), (48.0, 42.0, 0.50), "plinth")
    stage.box((-11.0, 18.5, -0.04), (17.0, 14.5, 0.12), "water")
    stage.box((-11.0, 11.2, 0.01), (17.5, 0.35, 0.08), "trim")
    stage.tube((11.5, 19.0, 0.0), (11.5, 19.0, 0.09), 5.6, "pad", sides=36)
    stage.finish("Showcase Stage", scene.collection)

    placements = [
        # Front row (two-wheelers + passenger fleet)
        ("Bicycle", (-12.5, -8.5, 0.0), -22.0),
        ("Scooter", (-9.0, -8.5, 0.0), -22.0),
        ("Motorcycle", (-5.5, -8.5, 0.0), -22.0),
        ("Sedan", (-1.0, -8.2, 0.0), -20.0),
        ("Suv", (3.8, -8.2, 0.0), -20.0),
        ("Taxi", (8.6, -8.2, 0.0), -20.0),
        ("PoliceCar", (13.4, -8.2, 0.0), -20.0),
        # Middle row (commercial & emergency fleet)
        ("DeliveryVan", (-13.0, 3.0, 0.0), -18.0),
        ("Ambulance", (-7.5, 3.0, 0.0), -18.0),
        ("Bus", (-0.5, 3.5, 0.0), -18.0),
        ("Truck", (7.5, 3.2, 0.0), -18.0),
        ("FireEngine", (14.2, 3.2, 0.0), -18.0),
        # Back row (marine vessels in water basin + helicopter over helipad)
        ("FishingBoat", (-15.5, 18.0, -0.08), -20.0),
        ("Ferry", (-7.2, 18.8, -0.10), -20.0),
        ("Helicopter", (11.5, 19.0, 1.35), -24.0),
    ]
    for model_id, loc, yaw_deg in placements:
        inst = bpy.data.objects.new("Showcase_" + model_id, None)
        scene.collection.objects.link(inst)
        inst.instance_type = "COLLECTION"
        inst.instance_collection = assets_by_id[model_id].collection
        inst.empty_display_size = 0.25
        inst.location = loc
        inst.rotation_euler = (0.0, 0.0, math.radians(yaw_deg))

    for name, loc, energy, color, target in (
        ("KeySun", (-18.0, -26.0, 30.0), 3.1, (1.0, 0.94, 0.86), (0.0, 4.5, 1.2)),
        ("FillSun", (24.0, -18.0, 22.0), 1.35, (0.78, 0.88, 1.0), (0.0, 4.5, 1.0)),
        ("RimSun", (0.0, 32.0, 20.0), 1.45, (0.90, 0.96, 1.0), (0.0, 5.0, 1.2)),
    ):
        ldata = bpy.data.lights.new(name, "SUN")
        ldata.energy = energy
        ldata.color = color
        lobj = bpy.data.objects.new(name, ldata)
        scene.collection.objects.link(lobj)
        lobj.location = loc
        _look_at(lobj, target)

    cam_data = bpy.data.cameras.new("FleetCam")
    cam_data.lens = 34.0
    cam_data.clip_end = 400.0
    cam = bpy.data.objects.new("FleetCam", cam_data)
    scene.collection.objects.link(cam)
    cam.location = (0.6, -36.5, 18.2)
    _look_at(cam, (0.6, 5.2, 1.1))
    scene.camera = cam
    scene.render.filepath = str(PREVIEW)
    return scene


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--render", action="store_true")
    parser.add_argument("--samples", type=int, default=32)
    args = parser.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])

    bpy.ops.wm.read_factory_settings(use_empty=True)
    source = bpy.context.scene
    source.name = "00 • Tài sản gốc"
    source.unit_settings.system = "METRIC"
    source.unit_settings.scale_length = 1
    PALETTE.update({k: material("Fleet " + k, *v) for k, v in COLORS.items()})
    OUT.mkdir(parents=True, exist_ok=True)
    PREVIEW.parent.mkdir(parents=True, exist_ok=True)

    categorized = (
        [(two_wheeler(k), "two_wheeler") for k in ("Bicycle", "Scooter", "Motorcycle")]
        + [(passenger(k, p), "passenger") for k, p in [("Sedan", "coral"), ("Suv", "enamel"), ("Taxi", "ochre"), ("PoliceCar", "navy")]]
        + [(commercial(k), "commercial") for k in ("DeliveryVan", "Ambulance", "Bus", "Truck", "FireEngine")]
        + [(boat("FishingBoat"), "marine"), (boat("Ferry"), "marine"), (helicopter(), "air")]
    )
    catalog_rows = []
    assets_by_id = {}
    for i, (a, cat) in enumerate(categorized):
        root = a.export()
        offset = (i % 5 * 12, i // 5 * 21, 0)
        root.location = offset
        a.collection.instance_offset = offset
        assets_by_id[a.name] = a
        catalog_rows.append(_asset_metrics(a, cat))

    catalog_data = {
        "collection": "Aurora Island Traffic, Marine & Air Fleet",
        "units": "metre",
        "blender_up": "Z",
        "blender_front": "-Y",
        "fbx_up": "Y",
        "fbx_forward": "-Z",
        "count": len(catalog_rows),
        "assets": catalog_rows,
    }
    CATALOG.write_text(json.dumps(catalog_data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    showcase = build_showcase_scene(assets_by_id, args.samples)
    bpy.context.window.scene = showcase
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=str(SOURCE), compress=True)
    if args.render:
        bpy.ops.render.render(write_still=True)
    print(f"Exported {len(categorized)} traffic models to {OUT}, catalog {CATALOG}, and {SOURCE}")


if __name__ == "__main__":
    main()

