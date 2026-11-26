#!/usr/bin/env python3
"""Author the replacement Classic-slot Roadster from Tesla's October 2026 photos.

All geometry is original, in the game's existing metre / +Z-forward wheel datum.
The five asset paths, object names and Unity metadata are deliberately retained.
Use --check to validate deterministic output without writing any asset.
"""

import argparse
import hashlib
import json
import math
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "Assets/03_Xe/TeslaRoadsterClassic"
PARTS = ("Body", "Glass", "Carbon", "Headlight", "Taillight")
AXLES = ((1.253, .335, .374), (-1.478, .350, .389))
PI = math.pi


def add(a, b):
    return tuple(x + y for x, y in zip(a, b))


def sub(a, b):
    return tuple(x - y for x, y in zip(a, b))


def mul(a, scale):
    return tuple(x * scale for x in a)


def dot(a, b):
    return sum(x * y for x, y in zip(a, b))


def cross(a, b):
    return (a[1]*b[2] - a[2]*b[1], a[2]*b[0] - a[0]*b[2], a[0]*b[1] - a[1]*b[0])


def unit(a):
    length = math.sqrt(dot(a, a))
    return mul(a, 1 / length) if length > 1e-22 else (0., 1., 0.)


def mix(a, b, t):
    if isinstance(a, tuple):
        return add(mul(a, 1-t), mul(b, t))
    return a + (b-a)*t


def profile(points, x):
    """Shape-preserving cubic interpolation; knots retain deliberate body creases."""
    if x <= points[0][0]:
        return points[0][1]
    if x >= points[-1][0]:
        return points[-1][1]
    for i, ((a, va), (b, vb)) in enumerate(zip(points, points[1:])):
        if a <= x <= b:
            slope = (vb-va)/(b-a)
            before = (va-points[i-1][1])/(a-points[i-1][0]) if i else slope
            after = (points[i+2][1]-vb)/(points[i+2][0]-b) if i+2 < len(points) else slope
            ma = 0 if before*slope <= 0 else math.copysign(min(abs(before), abs(slope)), slope)
            mb = 0 if after*slope <= 0 else math.copysign(min(abs(after), abs(slope)), slope)
            t = (x-a)/(b-a)
            return (2*t**3-3*t*t+1)*va + (t**3-2*t*t+t)*(b-a)*ma + (-2*t**3+3*t*t)*vb + (t**3-t*t)*(b-a)*mb
    raise ValueError(x)


class Mesh:
    def __init__(self, name):
        self.name = name
        self.vertices = []
        self.normals = []
        self.uv = []
        self.triangles = []
        self.features = []

    def feature(self, name):
        self.features.append(name)

    def triangle(self, points, normals=None, uv=None, outward=None):
        n = cross(sub(points[1], points[0]), sub(points[2], points[0]))
        if dot(n, n) < 1e-15:
            return
        if outward is not None and dot(n, outward) < 0:
            points = [points[i] for i in (0, 2, 1)]
            normals = [normals[i] for i in (0, 2, 1)] if normals else None
            uv = [uv[i] for i in (0, 2, 1)] if uv else None
            n = mul(n, -1)
        start = len(self.vertices)
        self.vertices.extend(points)
        self.normals.extend(normals or [unit(n)] * 3)
        self.uv.extend(uv or [(0., 0.), (1., 0.), (0., 1.)])
        self.triangles.append((start, start+1, start+2))

    def face(self, points, outward=None):
        for i in range(1, len(points)-1):
            self.triangle([points[0], points[i], points[i+1]], outward=outward)

    def grid(self, fn, nu, nv, outward):
        """Smooth within a patch, split normals at authored facet boundaries."""
        positions, normals, uvs = [], [], []
        for j in range(nv+1):
            v = j/nv
            for i in range(nu+1):
                u = i/nu
                p = fn(u, v)
                du = sub(fn(min(1, u+.0001), v), fn(max(0, u-.0001), v))
                dv = sub(fn(u, min(1, v+.0001)), fn(u, max(0, v-.0001)))
                normal = unit(cross(du, dv))
                ref = outward(p) if callable(outward) else outward
                if dot(normal, ref) < 0:
                    normal = mul(normal, -1)
                positions.append(p)
                normals.append(normal)
                uvs.append((u, v))
        for j in range(nv):
            for i in range(nu):
                a = j*(nu+1)+i
                for ids in ((a, a+1, a+nu+2), (a, a+nu+2, a+nu+1)):
                    pts = [positions[k] for k in ids]
                    ref = outward(pts[0]) if callable(outward) else outward
                    self.triangle(pts, [normals[k] for k in ids], [uvs[k] for k in ids], ref)

    def box(self, center, size):
        x, y, z = center
        a, b, c = (d*.5 for d in size)
        p = [(x+sx*a, y+sy*b, z+sz*c) for sx, sy, sz in
             ((-1,-1,-1),(1,-1,-1),(1,1,-1),(-1,1,-1),(-1,-1,1),(1,-1,1),(1,1,1),(-1,1,1))]
        for ids, normal in (((0,3,2,1),(0,0,-1)),((4,5,6,7),(0,0,1)),
                            ((0,4,7,3),(-1,0,0)),((1,2,6,5),(1,0,0)),
                            ((3,7,6,2),(0,1,0)),((0,1,5,4),(0,-1,0))):
            self.face([p[i] for i in ids], normal)

    def tube(self, points, radius, sides=6):
        if len(points) < 2:
            return
        rings = []
        for i, p in enumerate(points):
            direction = unit(sub(points[min(i+1, len(points)-1)], points[max(0, i-1)]))
            axis = (0., 1., 0.) if abs(direction[1]) < .9 else (0., 0., 1.)
            right = unit(cross(direction, axis))
            up = unit(cross(right, direction))
            rings.append([add(p, mul(add(mul(right, math.cos(k*2*PI/sides)),
                                        mul(up, math.sin(k*2*PI/sides))), radius)) for k in range(sides)])
        for i in range(len(rings)-1):
            for k in range(sides):
                q = (k+1) % sides
                middle = mix(points[i], points[i+1], .5)
                pts = [rings[i][k], rings[i][q], rings[i+1][q], rings[i+1][k]]
                self.face(pts, sub(mix(pts[0], pts[2], .5), middle))
        self.face(rings[0], sub(points[0], points[1]))
        self.face(rings[-1], sub(points[-1], points[-2]))

    def ring(self, center, axis, inner, outer, depth, segments=48):
        axis = unit(axis)
        right = unit(cross(axis, (0., 1., 0.) if abs(axis[1]) < .9 else (0., 0., 1.)))
        up = unit(cross(right, axis))
        def p(a, radius, d):
            return add(center, add(mul(axis, d), mul(add(mul(right, math.cos(a)), mul(up, math.sin(a))), radius)))
        for i in range(segments):
            a, b = i*2*PI/segments, (i+1)*2*PI/segments
            radial = add(mul(right, math.cos((a+b)*.5)), mul(up, math.sin((a+b)*.5)))
            self.face([p(a,inner,0),p(b,inner,0),p(b,outer,0),p(a,outer,0)], axis)
            self.face([p(a,outer,0),p(b,outer,0),p(b,outer,-depth),p(a,outer,-depth)], radial)
            self.face([p(a,inner,-depth),p(b,inner,-depth),p(b,inner,0),p(a,inner,0)], mul(radial,-1))

    def text(self):
        self.validate()
        # Unity OBJ conversion reflects X. Reflect indices and normals too.
        lines = ["# Tesla Roadster - October 2026 design reconstruction; original game geometry.",
                 "# Metres; +Z forward in Unity. Existing Classic-slot GUID is retained.",
                 "# Features: " + "; ".join(self.features), "o TeslaRoadsterClassic_" + self.name, "s 1"]
        unique, ids = {}, []
        for p, n, uv in zip(self.vertices, self.normals, self.uv):
            key = tuple(round(v, 6) for v in p+n+uv)
            if key not in unique:
                unique[key] = len(unique)+1
            ids.append(unique[key])
        for k in unique:
            lines.append(f"v {-k[0]:.6f} {k[1]:.6f} {k[2]:.6f}")
        for k in unique:
            lines.append(f"vt {k[6]:.6f} {k[7]:.6f}")
        for k in unique:
            lines.append(f"vn {-k[3]:.6f} {k[4]:.6f} {k[5]:.6f}")
        for tri in self.triangles:
            face = [ids[tri[i]] for i in (0,2,1)]
            lines.append("f " + " ".join(f"{k}/{k}/{k}" for k in face))
        return "\n".join(lines) + "\n", len(unique)

    def validate(self):
        if not self.triangles or len(self.triangles) > 40000:
            raise ValueError(f"Missing / over-budget geometry: {self.name}")
        for p, n, uv in zip(self.vertices, self.normals, self.uv):
            if not all(math.isfinite(x) for x in p+n+uv) or abs(dot(n,n)-1) > .001:
                raise ValueError(f"Invalid vertex stream: {self.name}")
            if abs(p[0]) > 1.06 or p[1] < .09 or p[1] > 1.24 or abs(p[2]) > 2.30:
                raise ValueError(f"Outside vehicle envelope: {self.name}: {p}")
        for tri in self.triangles:
            p, q, r = (self.vertices[i] for i in tri)
            normal = unit(cross(sub(q,p), sub(r,p)))
            if any(dot(normal, self.normals[i]) < -.015 for i in tri):
                raise ValueError(f"Inverted triangle/normal: {self.name}: {p} / {q} / {r}")


WIDTH = ((-2.235,.877),(-2.03,.924),(-1.65,.958),(-1.478,.963),(-1.08,.942),
         (-.55,.929),(.25,.929),(.78,.945),(1.253,.963),(1.65,.945),(1.95,.909),(2.235,.858))
BELT = ((-2.235,.814),(-1.85,.852),(-1.478,.860),(-1.10,.847),(-.60,.821),
        (.10,.793),(.78,.770),(1.253,.762),(1.60,.727),(1.95,.614),(2.235,.511))
HOOD = ((.86,.787),(1.20,.727),(1.65,.638),(2.0,.551),(2.235,.509))
CANOPY = ((-1.43,.894),(-1.08,1.037),(-.66,1.168),(-.28,1.186),
          (.06,1.175),(.38,1.036),(.86,.796))
CANOPY_WIDTH = ((-1.43,.751),(-1.08,.686),(-.66,.630),(-.28,.626),
                (.06,.633),(.38,.681),(.86,.755))
LAMP_TRIANGLE = ((.671,2.214),(.857,1.833),(.735,1.803))


def width(z):
    return profile(WIDTH,z)


def belt(z):
    return profile(BELT,z)


def hood_width(z):
    return mix(.755,.661,max(0,min(1,(z-.86)/1.375)))


def hood_height(x,z):
    return profile(HOOD,z)+.006*(1-(x/hood_width(z))**2)


def side_x(y,z):
    # A panel's section is expressed in actual height, independently of the wheel
    # cut. The old parameterization bent every body band around the opening.
    h = belt(z)
    t = max(0,min(1,(y-.184)/max(.1,h-.184)))
    # Two intentional bodyside facets meet below the rising shoulder. The lower
    # door tucks inward; the upper quarter swells over the wheel, as in the refs.
    inset = profile(((0.,.039),(.16,.042),(.70,.025),(.94,0.),(1.,.008)),t)
    return width(z)-inset


def side_normal(y,z,side):
    dy = (side_x(y+.0001,z)-side_x(y-.0001,z))/.0002
    dz = (side_x(y,z+.0001)-side_x(y,z-.0001))/.0002
    return unit((side,-dy,-dz))


def canopy_point(z,across):
    return (across*profile(CANOPY_WIDTH,z),profile(CANOPY,z)+.012*(1-across*across),z)


def fender_top(x,z):
    a,b = hood_width(z),width(z)-.011
    t = max(0,min(1,(abs(x)-a)/max(.01,b-a)))
    return mix(hood_height(a,z),belt(z),t)+.008*math.sin(t*PI)


def edge_normal(a,b):
    return (-(b[1]-a[1]),b[0]-a[0])


def clip_vertices(polygon,a,b,keep_inside):
    # Polygon vertices carry position, shading normal and UV; clipping therefore
    # opens a real recess without disrupting the panel's reflection field.
    if not polygon:
        return []
    n = edge_normal(a,b)
    def distance(vertex):
        p = vertex[0]
        return (abs(p[0])-a[0])*n[0]+(p[2]-a[1])*n[1]
    result = []
    previous = polygon[-1]
    before = distance(previous)
    for vertex in polygon:
        now = distance(vertex)
        pin = before >= -1e-10 if keep_inside else before <= 1e-10
        vin = now >= -1e-10 if keep_inside else now <= 1e-10
        if pin != vin:
            t = before/(before-now)
            result.append((mix(previous[0],vertex[0],t),unit(mix(previous[1],vertex[1],t)),
                           tuple(mix(p,q,t) for p,q in zip(previous[2],vertex[2]))))
        if vin:
            result.append(vertex)
        previous,before = vertex,now
    return result


def fender_patch(mesh,side):
    start = len(mesh.triangles)
    mesh.grid(lambda u,v:(side*mix(hood_width(mix(.86,2.235,v))+.0013,width(mix(.86,2.235,v))-.011,u),
                          fender_top(mix(hood_width(mix(.86,2.235,v))+.0013,width(mix(.86,2.235,v))-.011,u),mix(.86,2.235,v)),mix(.86,2.235,v)),
              14,80,(0,1,0))
    authored = mesh.triangles[start:]
    del mesh.triangles[start:]
    # Choose a counterclockwise XZ triangle for the bounded subtraction.
    hole = list(LAMP_TRIANGLE)
    area = sum(a[0]*b[1]-a[1]*b[0] for a,b in zip(hole,hole[1:]+hole[:1]))
    if area < 0:
        hole.reverse()
    def emit(poly):
        for k in range(1,len(poly)-1):
            v = (poly[0],poly[k],poly[k+1])
            mesh.triangle([p[0] for p in v],[p[1] for p in v],[p[2] for p in v],(0,1,0))
    for tri in authored:
        poly = [(mesh.vertices[i],mesh.normals[i],mesh.uv[i]) for i in tri]
        if max(p[0][2] for p in poly) < 1.78 or min(abs(p[0][0]) for p in poly) > .86:
            mesh.triangles.append(tri)
            continue
        for a,b in zip(hole,hole[1:]+hole[:1]):
            emit(clip_vertices(poly,a,b,False))
            poly = clip_vertices(poly,a,b,True)
            if not poly:
                break


def bodywork(body,carbon):
    body.feature("continuous smooth panels / genuine wheel cuts / creased fenders / recessed optical pockets")
    rear_z,rear_y,rear_r = AXLES[1]
    front_z,front_y,front_r = AXLES[0]
    spans = [(-2.235,rear_z-rear_r,None),(rear_z-rear_r,rear_z+rear_r,AXLES[1]),
             (rear_z+rear_r,front_z-front_r,None),(front_z-front_r,front_z+front_r,AXLES[0]),
             (front_z+front_r,2.235,None)]
    for side in (-1,1):
        for z0,z1,arch in spans:
            n = max(12,math.ceil((z1-z0)*50))
            first_triangle = len(body.triangles)
            def panel(u,v):
                z = mix(z0,z1,u)
                low = .184
                if arch:
                    axle,cy,r = arch
                    low = cy+math.sqrt(max(0,r*r-(z-axle)**2))
                y = mix(low,belt(z),v)
                return (side*side_x(y,z),y,z)
            body.grid(panel,n,10,(side,0,0))
            # Use the underlying unclipped panel normal at every vertex. Wheel
            # boundary curvature must never affect the broad body reflection.
            for tri in body.triangles[first_triangle:]:
                for index in tri:
                    p = body.vertices[index]
                    body.normals[index] = side_normal(p[1],p[2],side)

        for axle,cy,radius in AXLES:
            # Roll the painted aperture edge into its dark wheelhouse, with
            # matching positions instead of a coplanar ring laid over the body.
            def arch_return(u,v):
                a = u*PI
                r = radius+v*.006
                y,z = cy+r*math.sin(a),axle+r*math.cos(a)
                return (side*(side_x(y,z)-v*.027),y,z)
            body.grid(arch_return,96,4,lambda p:(side,.1,0))
            def liner(u,v):
                a = u*PI
                z = axle+(radius+.006)*math.cos(a)
                y = cy+(radius+.006)*math.sin(a)
                x = mix(side_x(y,z)-.025,.635,v)
                surface = hood_height(x,z) if z > .86 and x < hood_width(z) else fender_top(x,z) if z > .86 else belt(z)
                return (side*x,min(y,surface-.024),z)
            carbon.grid(liner,96,6,lambda p:(0,cy-p[1],axle-p[2]))

        # Narrow, rounded exposed side skirt; never a long box through the wheels.
        carbon.grid(lambda u,v:(side*(width(mix(-1.065,.875,u))-.022+.016*math.sin(v*PI)),
                                .132+v*.064,mix(-1.065,.875,u)),70,7,(side,0,0))
        # Broad painted shoulder meets the glass sill. The slight fall creates a
        # clean, continuous reflection above the door instead of a wire surround.
        body.grid(lambda u,v:(side*mix(.763,side_x(belt(mix(-1.43,.86,u)),mix(-1.43,.86,u)),v),
                              belt(mix(-1.43,.86,u))+.015*(1-v),mix(-1.43,.86,u)),100,8,(0,1,0))
        # Door shut lines are thin seams that follow the real surface.
        for z in (.775,):
            carbon.tube([(side*(side_x(y,z)+.0008),y,z) for y in [mix(.247,belt(z)-.004,i/24) for i in range(25)]],.0010,5)
        carbon.tube([(side*(side_x(y,z)+.001),y,z) for y,z in
                     [(mix(.270,1.08,i/48),mix(-.70,-.96,i/48)) for i in range(49)]],.0010,5)
        carbon.tube([(side*(side_x(.270,z)+.001),.270,z) for z in [mix(-.70,.775,i/60) for i in range(61)]],.0010,5)
        # Flush release and the small black repeater behind the front wheel.
        z = -.78
        x = side_x(.781,z)
        carbon.box((side*(x+.001),.781,z),(.003,.010,.095))
        body.box((side*(x+.003),.782,z-.003),(.002,.005,.075))
        carbon.face([(side*(side_x(y,z)+.002),y,z) for y,z in
                     ((.673,.84),(.652,.65),(.640,.67),(.655,.84))],(side,0,0))

    body.grid(lambda u,v:((u*2-1)*(hood_width(mix(.86,2.235,v))-.0012),
                          hood_height((u*2-1)*(hood_width(mix(.86,2.235,v))-.0012),mix(.86,2.235,v)),mix(.86,2.235,v)),
              36,80,(0,1,0))
    for side in (-1,1):
        fender_patch(body,side)
        # A recessed black substrate in the 2.5 mm panel gap, with no hovering tube.
        carbon.grid(lambda u,v:(side*(hood_width(mix(.87,2.23,v))+mix(-.0011,.0011,u)),
                                hood_height(hood_width(mix(.87,2.23,v)),mix(.87,2.23,v))-.002,mix(.87,2.23,v)),2,65,(0,1,0))
    # The stowed airfoil replaces this section of deck. A real opening lets the
    # linkage retract below the paint instead of leaving a spoiler on stilts.
    for z0,z1 in ((-2.235,-2.184),(-1.856,-1.43)):
        body.grid(lambda u,v,z0=z0,z1=z1:((u*2-1)*(width(mix(z0,z1,v))-.011),
                  belt(mix(z0,z1,v))+.009*(1-(u*2-1)**2),mix(z0,z1,v)),42,24,(0,1,0))
    front_fascia(body,carbon)
    rear_fascia(body,carbon)


def nose_z(x):
    return 2.246-.011*(abs(x)/.858)**4


def front_fascia(body,carbon):
    # Each nose cheek flows back into the front fender rather than forming a
    # detached rectangular block. Its subtle corner radius is in the surface.
    for side in (-1,1):
        body.grid(lambda u,v:(side*mix(mix(.691,.661,v),side_x(mix(.255,.511,v),2.235),u),
                              mix(.255,.511,v),nose_z(mix(mix(.691,.661,v),side_x(mix(.255,.511,v),2.235),u))),
                  12,10,(0,0,1))
        carbon.grid(lambda u,v:(side*mix(.691,.845,u),mix(.184,.254,v),nose_z(mix(.691,.845,u))-.004),
                    16,4,(0,0,1))
    # The actual mouth is recessed behind a thin painted top lip and two vertical
    # returns. No large grille or rows of projecting rectangular bars.
    body.grid(lambda u,v:((u*2-1)*.661,.511+v*.008,nose_z((u*2-1)*.661)-v*.009),60,2,(0,.1,1))
    carbon.grid(lambda u,v:((u*2-1)*mix(.675,.653,v),mix(.242,.500,v),
                            2.225-.011*(u*2-1)**2-.024*math.sin(v*PI)),64,14,(0,0,1))
    for side in (-1,1):
        carbon.grid(lambda u,v:(side*mix(mix(.691,.661,v),mix(.675,.653,v),u),
                                mix(.246,.500,v),mix(nose_z(side*mix(.691,.661,v)),2.218,u)),3,16,(0,0,1))
    carbon.grid(lambda u,v:((u*2-1)*mix(.700,.902,v),.177+.016*math.sin(PI*v)+.008*(1-(u*2-1)**2),
                            mix(2.137,2.269,v)-.029*(u*2-1)**4),48,8,(0,1,0))
    carbon.grid(lambda u,v:((u*2-1)*.902,mix(.167,.177,v),2.269-.029*(u*2-1)**4),48,2,(0,0,1))
    # Continuous cooling slit below the black crash panel.
    carbon.grid(lambda u,v:((u*2-1)*.664,.225+v*.006,2.235),48,1,(0,0,1))


def rear_z(x):
    return -2.243+.047*(abs(x)/.88)**4


def rear_fascia(body,carbon):
    # Complete painted fascia under the light blade. The licence recess is cut
    # into this panel rather than attaching a big, contrasting box to the car.
    def fascia_depth(x,y):
        channel=math.exp(-((y-.612)/.105)**2)
        return rear_z(x)+.064*channel*(1-(x/.90)**2)
    for lo,hi in ((-.878,-.18),(.18,.878)):
        body.grid(lambda u,v:(mix(lo,hi,u),mix(.520,.767,v),fascia_depth(mix(lo,hi,u),mix(.520,.767,v))),
                  36,14,(0,0,-1))
    for low,high in ((.520,.536),(.654,.767)):
        body.grid(lambda u,v:((u*2-1)*.18,mix(low,high,v),fascia_depth((u*2-1)*.18,mix(low,high,v))),16,5,(0,0,-1))
    carbon.face([(-.180,.536,-2.181),(.180,.536,-2.181),(.180,.654,-2.181),(-.180,.654,-2.181)],(0,0,-1))
    # An aluminium registration panel sits in the sculpted recess, with actual
    # edge thickness. It is deliberately small relative to the tail light.
    body.box((0.,.592,-2.197),(.282,.109,.009))
    for x in (-.157,.157):
        carbon.ring((x*.82,.632,-2.204),(0,0,-1),.0012,.003,.002,10)
    # Black lens channel follows the same outer corner as the bodywork.
    carbon.grid(lambda u,v:((u*2-1)*.884,.767+v*.047,rear_z((u*2-1)*.884)-.001),72,3,(0,0,-1))
    for side in (-1,1):
        body.grid(lambda u,v:(side*mix(.782,.878,u),mix(.280,.520,v),rear_z(mix(.782,.878,u))+.010*(1-v)),12,10,(0,0,-1))
    carbon.grid(lambda u,v:((u*2-1)*.819,mix(.190,.520,v),rear_z((u*2-1)*.819)+.058),48,12,(0,0,-1))


def glazing(body,glass,carbon):
    glass.feature("flush smoked bronze canopy / painted A-pillars and buttresses / frameless movable side glazing")
    glass.grid(lambda u,v:canopy_point(mix(-1.42,.85,v),u*2-1),48,120,(0,1,0))
    for side in (-1,1):
        def window(u,v):
            z = mix(-1.38,.845,u)
            top = canopy_point(z,side)
            lower = (side*.764,belt(z)+.019,z)
            return mix(lower,top,v)
        glass.grid(window,110,16,(side,0,0))
        # Solid 20 mm painted rails replace the old round wire-like surround.
        # The rear part widens naturally into a flying buttress.
        body.grid(lambda u,v:add(canopy_point(mix(-1.42,.85,u),side),
                                 (side*(.003+.022*v),.003-.014*v,0)),110,4,(side,.7,0))
        carbon.grid(lambda u,v:add(canopy_point(mix(-1.42,.85,u),side),
                                   (side*(.0005+.003*v),-.001,0)),100,2,(side,1,0))
        carbon.tube([(side*.765,belt(z)+.018,z) for z in [mix(-1.38,.845,i/90) for i in range(91)]],.0027,6)
        # Rear quarter panel has a painted surround, with a narrow black divider.
        carbon.tube([window((-.71+1.38)/2.225,v/20) for v in range(21)],.0026,6)
        body.grid(lambda u,v:(side*mix(profile(CANOPY_WIDTH,mix(-1.42,-.96,u))+.022,.780,v),
                              mix(profile(CANOPY,mix(-1.42,-.96,u))-.011,belt(mix(-1.42,-.96,u))+.014,v),mix(-1.42,-.96,u)),32,10,(side,1,0))
        # The supplied profile has flush side cameras/repeaters, not projecting
        # conventional mirror pods. Rear-view rendering remains the game camera's.
        carbon.box((side*(side_x(.665,.68)+.002),.665,.68),(.007,.019,.062))
    # The lower windshield has a dark frit, hiding the dashboard/glass join.
    for z in (.849,-1.419):
        carbon.tube([canopy_point(z,mix(-1,1,i/64)) for i in range(65)],.003,6)


def lighting(body,headlights,taillights,carbon):
    headlights.feature("continuous front signature / open triangular light pockets with recessed projector rows")
    headlights.grid(lambda u,v:((u*2-1)*.658,.510+v*.004,nose_z((u*2-1)*.658)+.0015),72,1,(0,0,1))
    for side in (-1,1):
        outer = [(side*x,fender_top(x,z),z) for x,z in LAMP_TRIANGLE]
        centre = mul(tuple(sum(v[i] for v in outer) for i in range(3)),1/3)
        inner = [add(mix(centre,p,.92),(0,-.014,0)) for p in outer]
        for i in range(3):
            j = (i+1)%3
            carbon.face([outer[i],outer[j],inner[j],inner[i]],(0,1,.4))
        carbon.face(inner,(0,1,.4))
        # Broad optics follow the triangular face and remain below the cut panel.
        for i in range(6):
            t = (i+.5)/6
            x = mix(.746,.838,t)
            z = mix(1.830,1.850,t)
            def p(x,z):return (side*x,fender_top(x,z)-.003,z)
            headlights.face([p(x-.006,z),p(x+.006,z+.002),p(x+.006,z+.028),p(x-.006,z+.026)],(0,1,.3))
    taillights.feature("unbroken 1.75 m red rear blade / wraparound ends")
    taillights.grid(lambda u,v:((u*2-1)*.878,.782+v*.012+.003*(1-(u*2-1)**2),rear_z((u*2-1)*.878)-.004),110,2,(0,0,-1))
    for side in (-1,1):
        taillights.grid(lambda u,v:(side*mix(.878,.914,u),.782+v*.012,mix(rear_z(.878),-2.097,u)-.003),16,1,(side,0,-1))


def rear_aero(body,carbon):
    carbon.feature("rounded integrated suction plenum / four recessed fans / nozzle collars / tapered diffuser strakes")
    # One continuous rounded perimeter around the propulsion insert, with an
    # inset face and deep individual ducts. All detail is inside the bumper.
    outline = [(-.64,.475),(.64,.475),(.714,.432),(.714,.203),(.658,.164),
               (-.658,.164),(-.714,.203),(-.714,.432)]
    centre = (0,.320)
    outer,inner = [],[]
    for x,y in outline:
        outer.append((x,y,-2.216))
        inner.append((mix(centre[0],x,.965),mix(centre[1],y,.965),-2.232))
    for i in range(len(outline)):
        j = (i+1)%len(outline)
        carbon.face([outer[i],outer[j],inner[j],inner[i]],(0,0,-1))
    carbon.face([(x,y,-2.103) for x,y in reversed(outline)],(0,0,-1))
    # The spaces between the circular ducts are dark, recessed surfaces; they do
    # not become a stack of thick exposed boxes or plates.
    for x in (-.45,-.15,.15,.45):
        carbon.ring((x,.435,-2.238),(0,0,-1),.039,.055,.061,48)
        carbon.ring((x,.283,-2.205),(0,0,-1),.098,.105,.095,56)
        carbon.ring((x,.283,-2.126),(0,0,-1),.012,.026,.012,24)
        for blade in range(9):
            a = blade*2*PI/9
            carbon.grid(lambda u,v,a=a:(x+math.cos(a+.31*u+mix(-.055,.055,v))*mix(.025,.098,u),
                                        .283+math.sin(a+.31*u+mix(-.055,.055,v))*mix(.025,.098,u),
                                        -2.139-.017*math.sin(v*PI)),6,3,(0,0,-1))
        carbon.face([(x-.136,.179,-2.177),(x+.136,.179,-2.177),(x+.136,.184,-2.177),(x-.136,.184,-2.177)],(0,0,-1))
    for x in (-.60,-.30,0,.30,.60):
        carbon.box((x,.283,-2.149),(.011,.201,.024))
    carbon.grid(lambda u,v:((u*2-1)*mix(.640,.846,v),mix(.125,.172,v),mix(-1.75,-2.262,v)),40,16,(0,-1,-.2))
    for x in (-.76,-.51,-.255,.255,.51,.76):
        carbon.grid(lambda u,v:(x+mix(-.004,.004,u),mix(.133,.192,v),mix(-1.78,-2.258,v)),1,12,(0,1,-.2))
    # The active airfoil/endplates are owned by RoadsterActiveAero; only its
    # recessed mounting channel belongs to the static body mesh.
    carbon.grid(lambda u,v:((u*2-1)*.908,.794,mix(-1.856,-2.184,v)),42,6,(0,1,0))
    for z in (-1.856,-2.184):
        carbon.grid(lambda u,v,z=z:((u*2-1)*(width(z)-.012),mix(.794,belt(z),v),z),42,3,(0,0,1 if z< -2 else -1))
    for side in (-1,1):
        # Cooling louvres are narrow, recessed and aligned with the deck surface.
        for i in range(6):
            z = -1.51-i*.043
            carbon.grid(lambda u,v,z=z:(side*mix(.388,.573,u),belt(z)+.002,mix(z-.003,z+.003,v)),12,1,(0,1,0))


def validate_saved(text, name):
    positions, normals, uv, faces = [], [], [], []
    for line in text.splitlines():
        fields = line.split()
        if not fields:
            continue
        if fields[0] == 'v':
            positions.append(tuple(map(float,fields[1:])))
        elif fields[0] == 'vn':
            normals.append(tuple(map(float,fields[1:])))
        elif fields[0] == 'vt':
            uv.append(tuple(map(float,fields[1:])))
        elif fields[0] == 'f':
            faces.append([tuple(int(v)-1 for v in point.split('/')) for point in fields[1:]])
    if not positions or len(positions) != len(normals) or len(positions) != len(uv):
        raise ValueError(f"Incomplete saved OBJ: {name}")
    for face in faces:
        for p,t,n in face:
            if not (0 <= p < len(positions) and 0 <= t < len(uv) and 0 <= n < len(normals)):
                raise ValueError(f"Invalid saved OBJ index: {name}")
        p,q,r = (positions[v[0]] for v in face)
        normal = cross(sub(q,p),sub(r,p))
        if dot(normal,normal) < 1e-16:
            raise ValueError(f"Degenerate saved triangle: {name}")
        normal = unit(normal)
        if any(dot(normal,normals[v[2]]) < -.02 for v in face):
            raise ValueError(f"Inverted saved triangle: {name}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--check',action='store_true',help='Validate and compare without writing.')
    args = parser.parse_args()
    meshes = {part:Mesh(part) for part in PARTS}
    bodywork(meshes['Body'],meshes['Carbon'])
    glazing(meshes['Body'],meshes['Glass'],meshes['Carbon'])
    lighting(meshes['Body'],meshes['Headlight'],meshes['Taillight'],meshes['Carbon'])
    rear_aero(meshes['Body'],meshes['Carbon'])
    metadata = {p:p.read_bytes() for p in OUT.glob('*.meta')}
    if len(metadata) != 5:
        raise ValueError('Expected the five existing model metadata files; refusing to replace asset identities.')
    summary, digest, generated = {}, hashlib.sha256(), {}
    for part in PARTS:
        mesh = meshes[part]
        text, count = mesh.text()
        validate_saved(text,part)
        path = OUT / ('TeslaRoadsterClassic_' + part + '.obj')
        data = text.encode('utf-8')
        generated[path] = data
        if args.check:
            if not path.exists() or path.read_bytes() != data:
                raise ValueError('Generated model differs: ' + str(path.relative_to(ROOT)))
        digest.update(data)
        summary[part] = {'vertices':count,'triangles':len(mesh.triangles)}
    if not args.check:
        for path,data in generated.items():
            if not path.exists() or path.read_bytes() != data:
                path.write_bytes(data)
    if any(p.read_bytes() != before for p,before in metadata.items()):
        raise ValueError('Existing model metadata changed.')
    print(json.dumps(summary,indent=2))
    print('PASS: finite geometry, normals/winding, saved OBJ indices, bounded mesh budgets and unchanged .meta.')
    print('Model SHA-256: ' + digest.hexdigest())


if __name__ == '__main__':
    main()
