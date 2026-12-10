"""Export the three off-road vehicles and include the two original Roadsters in Blender."""
from math import cos, pi, sin
from pathlib import Path
import sys
from tempfile import TemporaryDirectory

import bmesh
import bpy
from mathutils import Vector


PROJECT = Path(__file__).resolve().parents[2]
ASSETS = PROJECT / "Assets" / "03_Xe"
PARTS = ("Body", "Glass", "Carbon", "Headlight", "Taillight")
PAINTS = {
    "Apex": (.06, .33, .64), "Thrust": (.70, .055, .075),
    "Jeep": (.18, .35, .13), "Buggy": (.96, .39, .035), "Monster": (.25, .09, .47),
}
active = None
materials = {}


def to_blender(point):
    x, height, nose = point
    return (x, -nose, height)


def material(name, tint, metallic=0., roughness=.38):
    value = bpy.data.materials.new(name)
    value.diffuse_color = (*tint, 1.)
    value.use_nodes = True
    shader = value.node_tree.nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = value.diffuse_color
    shader.inputs["Metallic"].default_value = metallic
    shader.inputs["Roughness"].default_value = roughness
    return value


def place(obj, part):
    for collection in list(obj.users_collection):
        collection.objects.unlink(obj)
    active.children[f"{active.name} {part}"].objects.link(obj)
    obj.data.materials.append(materials[part])
    return obj


def geometry(name, part, points, faces, smooth=False):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata([to_blender(p) for p in points], [], faces)
    mesh.update()
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    bm.to_mesh(mesh)
    bm.free()
    for face in mesh.polygons:
        face.use_smooth = smooth
    return place(bpy.data.objects.new(name, mesh), part)


def bevel(obj, radius, steps=3):
    if radius:
        edit = obj.modifiers.new("Panel edge radius", "BEVEL")
        edit.width = radius
        edit.segments = steps
        normals = obj.modifiers.new("Panel normals", "WEIGHTED_NORMAL")
        normals.keep_sharp = True


def box(name, part, center, dimensions, radius=.035):
    bpy.ops.mesh.primitive_cube_add(size=1, location=to_blender(center))
    obj = bpy.context.object
    obj.name = name
    x, height, nose = dimensions
    obj.scale = (x, nose, height)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    bevel(place(obj, part), radius)
    return obj


def tube(name, part, start, end, radius=.04, sides=12):
    a, b = Vector(to_blender(start)), Vector(to_blender(end))
    bpy.ops.mesh.primitive_cylinder_add(vertices=sides, radius=radius, depth=(b-a).length,
                                        location=(a+b)*.5)
    obj = bpy.context.object
    obj.name = name
    obj.rotation_euler = (b-a).to_track_quat("Z", "Y").to_euler()
    place(obj, part)
    for face in obj.data.polygons:
        face.use_smooth = len(face.vertices) == 4
    return obj


def sheet(name, part, points, thickness=.019):
    obj = geometry(name, part, points, [tuple(range(len(points)))])
    solid = obj.modifiers.new("Panel thickness", "SOLIDIFY")
    solid.thickness = thickness
    bevel(obj, min(thickness*.33, .011), 2)
    return obj


def side(name, part, side_sign, points):
    return sheet(name, part, [(x * side_sign, y, z) for x, y, z in points])


def mark_door(obj, sign, rear=False):
    # Unity's OBJ importer reverses X when it converts the source handedness.
    obj["closure"] = ("RearLeft" if sign > 0 else "RearRight") if rear else ("Leaf" if sign > 0 else "Passenger")
    return obj


def mark_cargo(obj):
    obj["closure"] = "Cargo"
    return obj


def import_original_roadster(directory, prefix):
    with TemporaryDirectory(prefix="aurora-roadster-") as temp:
        for part in PARTS:
            model = directory / f"{prefix}_{part}.obj"
            staged = Path(temp) / model.name
            # The original meshes use runtime Unity materials.
            lines = model.read_text(encoding="ascii").splitlines(keepends=True)
            staged.write_text("".join(line for line in lines if not line.startswith("mtllib ")),
                              encoding="ascii", newline="\n")
            bpy.ops.wm.obj_import(filepath=str(staged), forward_axis="NEGATIVE_Z", up_axis="Y")
            for obj in bpy.context.selected_objects:
                if obj.type != "MESH":
                    continue
                obj.name = f"{prefix} {part}"
                obj.data.materials.clear()
                place(obj, part)


def arch(name, part, axle, hub_y, radius, inner_x, outer_x):
    for sign in (-1, 1):
        points = []
        for i in range(21):
            a = pi*i/20
            for x, r in ((inner_x,radius+.07),(outer_x,radius+.045),(outer_x,radius),(inner_x,radius)):
                points.append((x*sign, hub_y + r*sin(a), axle + r*cos(a)))
        faces = []
        for i in range(20):
            for j in range(4):
                a, b = i*4+j, i*4+(j+1)%4
                faces.append((a,a+4,b+4,b))
        geometry(name, part, points, faces, True)


def utility(monster):
    lift = .58 if monster else 0.
    half = 1.07 if monster else .88
    nose = 2.63 if monster else 2.10
    rear = -2.54 if monster else -2.05
    ro = .79 if monster else .488
    fx, rx = ((1.57,-1.62) if monster else (1.27,-1.33))
    deck = 1.08 + lift
    box("Box-section frame", "Carbon", (0,.57+lift,-.05), (half*1.53,.22,nose-rear-.30), .075)
    box("Cab floor pan", "Carbon", (0,.71+lift,-.14), (half*1.87,.14,2.40), .047)
    box("Sloping hood skin", "Body", (0,deck+.003,(nose+.63)*.5), (half*1.86,.182,nose-.62), .072)
    box("Low hood centre", "Body", (0,deck+.079,(nose+.83)*.5), (half*1.07,.074,nose-.95), .030)
    box("Radiator inset", "Carbon", (0,deck-.035,nose+.006), (half*1.84,.39,.083), .041)
    for i in range(-3, 4):
        box("Recessed grille fin", "Body", (i*half*.187,deck-.031,nose+.051), (.037,.284,.028), .012)
    box("Front recovery bumper", "Carbon", (0,.70+lift,nose+.11), (half*2.04,.203,.36), .049)
    box("Rear bumper", "Carbon", (0,.715+lift,rear-.053), (half*2.01,.20,.29), .052)
    if monster:
        box("Pickup bed", "Body", (0,.995+lift,-1.68), (half*1.84,.245,1.66), .065)
        mark_cargo(box("Tailgate", "Body", (0,deck+.035,rear+.088), (half*1.95,.390,.18), .052))
        mark_cargo(box("Tailgate handle", "Carbon", (0,deck+.132,rear-.015), (.30,.068,.052), .023))
        for line in range(-5, 6):
            box("Ribbed bed liner", "Carbon", (line*.136,deck+.052,-1.62), (.077,.022,1.50), .009)
        for sign in (-1, 1):
            box("Pickup bed side", "Body", (sign*half*.83,deck+.048,-1.70), (.234,.36,1.55), .043)
            for axle in (fx, rx):
                tube("Visible diagonal suspension", "Carbon", (sign*.36,.90,axle+.34),
                     (sign*1.0,.79,axle), .079)
                tube("Coilover body", "Body", (sign*.69,1.27,axle-.16),
                     (sign*1.19,.79,axle), .061)
    else:
        mark_cargo(box("Swing-out tailgate", "Body", (0,1.021,-2.02), (half*1.87,.42,.13), .046))
        mark_cargo(box("Tailgate handle", "Carbon", (-.49,1.186,-2.102), (.20,.047,.042), .015))
        box("Cargo loading sill", "Carbon", (0,.812,-1.99), (half*1.92,.09,.18), .021)
        box("Cargo floor mat", "Carbon", (0,.811,-1.696), (half*1.75,.035,.55), .025)
        for sign in (-1, 1):
            tube("Roof rack rail", "Carbon", (sign*.65,1.92,-1.67), (sign*.65,1.92,.30), .026)
        for z in (-1.59,-1.13,-.66,-.19,.24):
            tube("Roof rack crossbar", "Carbon", (-.67,1.92,z), (.67,1.92,z), .023)
        mark_cargo(tube("Rear spare tyre", "Carbon", (0,1.18,rear-.06), (0,1.18,rear-.31), .33, 32))
        mark_cargo(tube("Spare wheel centre", "Body", (0,1.18,rear-.29), (0,1.18,rear-.34), .17, 20))
    roof_y = (2.15 if monster else 1.82) + lift
    back = -.88 if monster else -1.96
    roof_front, base_front = .32, .748
    pillar_w = half*.87
    box("Hardtop", "Body", (0,roof_y-.019,(back+roof_front)*.5),
        (pillar_w*2+.08,.125,roof_front-back+.13), .060)
    box("Windshield sill and scuttle", "Carbon", (0,deck+.103,.717),
        (half*1.95,.143,.156), .038)
    box("Sealed front footwell", "Carbon", (0,deck-.091,.714),
        (half*1.82,.31,.129), .030)
    if monster:
        box("Cab rear bulkhead", "Carbon", (0,deck-.087,back-.045),
            (half*1.90,.387,.130), .039)
    for sign in (-1, 1):
        x = sign*pillar_w
        box("Continuous side rocker", "Body", (sign*half*.947,.808+lift,(back+.81)*.5),
            (.128,.217,.81-back), .039)
        mark_door(box("Door panel", "Body", (sign*(half-.022),deck-.034,-.04),
            (.105,.414,.98), .035), sign)
        box("Front fender and pillar footing", "Body", (sign*half*.92,deck-.059,.63),
            (.158,.413,.449), .048)
        mark_door(box("Padded interior door trim", "Carbon", (sign*half*.905,deck+.039,-.05),
            (.078,.253,1.08), .031), sign)
        mark_door(box("Pull handle", "Carbon", (sign*(half+.04),deck+.11,-.36), (.045,.048,.15), .014), sign)
        mark_door(box("Lower door protection", "Carbon", (sign*(half+.028),deck-.144,-.045), (.035,.055,.84), .013), sign)
        mark_door(box("Indoor pull grip", "Carbon", (sign*half*.84,deck+.075,-.19), (.09,.054,.30), .022), sign)
        for z, bottom in ((roof_front,base_front),(-.55,-.55),(back,back-.07)):
            tube("Cab pillar", "Body", (x,roof_y-.038,z), (sign*half*.96,deck+.096,bottom), .043)
        mark_door(side("Cab door glass", "Glass", sign, [(pillar_w,roof_y-.091,roof_front),
            (pillar_w,roof_y-.091,-.51),(half*.956,deck+.177,-.51),(half*.956,deck+.177,base_front)]), sign)
        if monster:
            box("Rear quarter of pickup cab", "Body", (sign*(half-.065),deck-.019,-.701),
                (.148,.412,.365), .042)
            side("Pickup quarter window", "Glass", sign, [(pillar_w,roof_y-.091,-.58),
                (pillar_w,roof_y-.091,back),(half*.954,deck+.177,back-.04),(half*.954,deck+.177,-.58)])
        else:
            mark_door(sheet("Rear door outer skin", "Body", [(sign*(half-.018),deck+.152,-.58),
                (sign*(half-.018),deck+.152,-1.54),(sign*(half-.018),deck-.03,-1.53),
                (sign*(half-.018),deck-.227,-.96),(sign*(half-.018),deck-.23,-.59)], .085), sign, rear=True)
            mark_door(box("Rear door interior", "Carbon", (sign*half*.91,deck+.072,-1.04), (.105,.16,.89), .038), sign, rear=True)
            mark_door(box("Rear pull handle", "Carbon", (sign*(half+.042),deck+.109,-1.38), (.046,.050,.15), .014), sign, rear=True)
            mark_door(side("Rear door window", "Glass", sign, [(pillar_w,roof_y-.091,-.59),
                (pillar_w,roof_y-.091,-1.51),(half*.954,deck+.177,-1.54),(half*.954,deck+.177,-.59)]), sign, rear=True)
            box("Cargo quarter shoulder", "Body", (sign*(half-.039),deck-.027,-1.765), (.116,.355,.414), .034)
            side("Cargo quarter window", "Glass", sign, [(pillar_w,roof_y-.091,-1.56),
                (pillar_w,roof_y-.091,back),(half*.954,deck+.177,back-.02),(half*.954,deck+.177,-1.56)])
        box("Mirror base seated on pillar footing", "Carbon", (sign*half*.97,deck+.092,.614),
            (.133,.151,.181), .027)
        tube("Mirror arm", "Carbon", (sign*half*.98,deck+.101,.619),
             (sign*(half+.209),deck+.252,.57), .038)
        box("Square mirror", "Carbon", (sign*(half+.24),deck+.26,.57), (.166,.145,.096), .024)
        if monster:
            box("Twin LED headlamps", "Headlight", (sign*half*.743,deck,nose+.065), (.275,.145,.070), .024)
        else:
            tube("Round headlamp bezel", "Carbon", (sign*.66,deck,nose+.035),(sign*.66,deck,nose+.065), .144, 28)
            tube("Round headlamp", "Headlight", (sign*.66,deck,nose+.065),(sign*.66,deck,nose+.086), .118, 28)
        box("Tall tail lamp", "Taillight", (sign*half*.86,deck-.005,rear-.018), (.112,.225,.055), .020)
    sheet("Upright windshield", "Glass", [(-pillar_w,roof_y-.076,roof_front),(pillar_w,roof_y-.076,roof_front),
          (half*.959,deck+.178,base_front),(-half*.959,deck+.178,base_front)])
    back_glass = sheet("Back window", "Glass", [(-pillar_w,roof_y-.068,back),(pillar_w,roof_y-.068,back),
          (half*.94,deck+.167,back-.076),(-half*.94,deck+.167,back-.076)])
    if not monster:
        mark_cargo(back_glass)
        for sign in (-1, 1):
            mark_cargo(tube("Tailgate window frame", "Carbon", (sign*pillar_w,roof_y-.074,back),
                (sign*half*.94,deck+.164,back-.077), .027))
        mark_cargo(tube("Tailgate upper window frame", "Carbon", (-pillar_w,roof_y-.074,back),
            (pillar_w,roof_y-.074,back), .026))
    for axle in (fx, rx):
        arch("Moulded wheel arch", "Carbon", axle, ro, ro+.115, half*.915, half+.12)


def buggy():
    box("Shallow floor tub", "Carbon", (0,.503,-.04), (1.39,.159,2.86), .061)
    box("Skid plate", "Carbon", (0,.438,0), (1.3,.078,2.94), .064)
    hood = box("Narrow tapered front pod", "Body", (0,.82,1.32), (1.13,.24,1.33), .081)
    hood.rotation_euler.x = .11
    box("Front firewall and windshield foot", "Carbon", (0,.769,.866), (1.34,.285,.145), .046)
    box("Lower rear cabin bulkhead", "Carbon", (0,.723,-1.133), (1.33,.348,.13), .031)
    box("Rear engine cover", "Body", (0,.87,-1.54), (1.15,.30,.91), .08)
    box("Radiator", "Carbon", (0,.765,1.978), (.77,.18,.13), .028)
    for sign in (-1, 1):
        x = sign*.68
        box("Lower body side sill", "Body", (x,.641,-.105), (.116,.246,2.21), .043)
        box("Recessed inner side padding", "Carbon", (sign*.66,.803,-.17), (.061,.147,1.80), .026)
        low_front, high_front = (x,.78,.91),(sign*.578,1.65,.29)
        low_back, high_back = (x,.81,-1.27),(sign*.578,1.69,-.76)
        for a, b in ((low_front,high_front),(low_back,high_back),(high_front,high_back),
                     (low_front,low_back)):
            tube("Powder-coated roll cage", "Carbon", a,b,.048)
        mark_door(tube("Powder-coated side door rail", "Carbon", (x,.91,-1.25),(sign*.64,1.132,.659), .048), sign)
        mark_door(side("Angular door infill", "Body", sign, [(.709,.708,.86),(.707,1.088,.43),
            (.707,.977,-.91),(.706,.708,-1.23)]), sign)
        mark_door(box("Rally door pull", "Carbon", (sign*.719,.952,-.56), (.050,.051,.172), .015), sign)
        for z in (-1.34,1.34):
            tube("Exposed control arm", "Carbon", (sign*.34,.61,z+.28),(sign*1.0,.473,z), .052)
            tube("Coilover", "Body", (sign*.50,.868,z-.14),(sign*.96,.48,z), .040)
        box("LED rally pod", "Headlight", (sign*.435,.805,1.969), (.236,.147,.105), .030)
        box("Rear marker", "Taillight", (sign*.44,.842,-2.027), (.237,.094,.055), .018)
    for z,y in ((.29,1.65),(-.76,1.69),(-1.90,.65),(1.96,.60)):
        tube("Cross brace", "Carbon", (-.596,y,z),(.596,y,z), .043)
    sheet("Roof visor", "Body", [(-.596,1.66,.32),(.596,1.66,.32),(.589,1.71,-.79),(-.589,1.71,-.79)], .05)
    sheet("Rally windshield", "Glass", [(-.55,1.615,.30),(.55,1.615,.30),
          (.66,.90,.899),(-.66,.90,.899)], .013)
    for axle in (-1.34,1.34):
        arch("Formed mudguard", "Body", axle,.475,.56,.83,1.085)
        for sign in (-1, 1):
            for z in (axle-.31, axle+.31):
                tube("Mudguard mounting brace", "Carbon", (sign*.67,.755,z),
                     (sign*.867,.980,z), .029)


def tire(radius, half_width, aggressive):
    # Unity generates the swappable rims and calipers. This tread jacket is Blender geometry.
    blocks = 25 if aggressive else 32
    for i in range(blocks):
        for lane in (-1, 0, 1):
            a = 2*pi*(i + lane*.22)/blocks
            r = radius - (.036 if aggressive else .022)
            obj = box("Staggered tread lug", "Tread",
                      (lane*half_width*.59,r*cos(a),r*sin(a)),
                      (half_width*.74,.068 if aggressive else .041,radius*2*pi/blocks*.61), .007)
            obj.rotation_euler.x = -a


def display_wheels(tire_specs, tread_objects):
    for index, (x, radius, z, half_width) in enumerate(tire_specs):
        center = Vector(to_blender((x, radius + .001, z)))
        for tread in tread_objects:
            lug = tread.copy()
            active.children[f"{active.name} Display Wheels"].objects.link(lug)
            lug.location += center
        bpy.ops.mesh.primitive_torus_add(major_segments=36, minor_segments=12,
            location=center, rotation=(0., pi*.5, 0.), major_radius=radius*.76,
            minor_radius=radius*(.19 if tread_objects else .24))
        rubber = bpy.context.object
        rubber.name = f"Wheel {index+1} tyre"
        rubber.scale.z = half_width / (radius*(.19 if tread_objects else .24))
        place(rubber, "Display Wheels")
        for face in rubber.data.polygons:
            face.use_smooth = True
        sign = -1 if x < 0 else 1
        edge = x + half_width*sign*.88
        tube(f"Wheel {index+1} alloy", "Display Rims",
            (edge, radius,z), (edge-sign*.11,radius,z), radius*.59, 32)
        tube(f"Wheel {index+1} hub", "Display Rims",
            (edge+sign*.009,radius,z), (edge+sign*.027,radius,z), radius*.17, 18)


def export_obj(path, objects):
    path.parent.mkdir(parents=True, exist_ok=True)
    deps = bpy.context.evaluated_depsgraph_get()
    with path.open("w", encoding="ascii", newline="\n") as out:
        out.write("# Aurora Island vehicle sculpted in Blender\no default\ns 1\n")
        offset = 1
        normal_offset = 1
        for obj in objects:
            evaluated = obj.evaluated_get(deps)
            mesh = evaluated.to_mesh()
            matrix = evaluated.matrix_world
            normal_matrix = matrix.to_3x3().inverted_safe().transposed()
            for vertex in mesh.vertices:
                x, z, y = matrix @ vertex.co
                out.write(f"v {x:.6f} {y:.6f} {-z:.6f}\n")
            for normal in mesh.corner_normals:
                n = (normal_matrix @ normal.vector).normalized()
                out.write(f"vn {n.x:.6f} {n.z:.6f} {-n.y:.6f}\n")
            for face in mesh.polygons:
                corners = (f"{offset+mesh.loops[k].vertex_index}//{normal_offset+k}" for k in face.loop_indices)
                out.write("f " + " ".join(corners) + "\n")
            offset += len(mesh.vertices)
            normal_offset += len(mesh.loops)
            evaluated.to_mesh_clear()


def export_closures(directory, collection):
    for part in ("Body", "Carbon", "Glass"):
        objects = list(collection.children[f"{collection.name} {part}"].objects)
        roles = sorted({obj["closure"] for obj in objects if "closure" in obj})
        if not roles:
            continue
        fixed = [obj for obj in objects if "closure" not in obj]
        filename = f"{collection.name}_{part}"
        export_obj(directory / f"{filename}_Fixed.obj", fixed)
        for role in roles:
            export_obj(directory / f"{filename}_{role}.obj", [obj for obj in objects if obj.get("closure") == role])


def create(name, model, tread=None):
    global active, materials
    active = bpy.data.collections.new(name)
    bpy.context.scene.collection.children.link(active)
    for part in (*PARTS, "Tread", "Display Wheels", "Display Rims"):
        active.children.link(bpy.data.collections.new(f"{name} {part}"))
    materials = {
        "Body": material(name + " Paint", PAINTS[name], .52, .28),
        "Glass": material(name + " Glass", (.095,.16,.215), .44, .14),
        "Carbon": material(name + " Trim", (.025,.035,.049), .32, .41),
        "Headlight": material(name + " Headlights", (.64,.89,1.), .18, .23),
        "Taillight": material(name + " Rear LEDs", (.72,.028,.052), .23, .26),
        "Tread": material(name + " Tread Rubber", (.024,.023,.025), .0, .78),
        "Display Wheels": material(name + " Wheel Rubber", (.027,.031,.04), .10, .55),
        "Display Rims": material(name + " Alloy Rims", (.42,.49,.58), .72, .28),
    }
    model()
    if tread:
        tire(*tread)
    return active


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    apex_dir = ASSETS / "TeslaRoadster2026"
    thrust_dir = ASSETS / "TeslaRoadsterClassic"
    offroad_dir = ASSETS / "Resources/AuroraPlayerCars"
    entries = [
        ("Apex", lambda: import_original_roadster(apex_dir, "TeslaRoadster"), None),
        ("Thrust", lambda: import_original_roadster(thrust_dir, "TeslaRoadsterClassic"), None),
        ("Jeep", lambda: utility(False), (.488,.17,False)),
        ("Buggy", buggy, (.475,.157,False)),
        ("Monster", lambda: utility(True), (.79,.35,True)),
    ]
    doors_only = "--walkaround-doors" in sys.argv
    utility_only = "--utility-meshes" in sys.argv
    for name, builder, tread in entries:
        if (doors_only or utility_only) and tread is None:
            continue
        if doors_only:
            collection = create(name, builder)
            export_closures(offroad_dir / "Doors", collection)
            continue
        collection = create(name, builder, tread)
        if tread:
            for part in (*PARTS, "Tread"):
                export_obj(offroad_dir / f"{name}_{part}.obj", collection.children[f"{name} {part}"].objects)
            export_closures(offroad_dir / "Doors", collection)
        if utility_only:
            continue
        values = {
            "Apex": (.805,.334,.349,1.253,-1.478,.137),
            "Thrust": (.805,.334,.349,1.253,-1.478,.137),
            "Jeep": (.90,.488,.488,1.27,-1.33,.169),
            "Buggy": (1.,.475,.475,1.34,-1.34,.159),
            "Monster": (1.26,.79,.79,1.57,-1.62,.343),
        }
        track, front_radius, rear_radius, front, rear, half_width = values[name]
        display_wheels([(sign*track,radius,z,half_width) for sign in (-1,1)
                        for radius,z in ((front_radius,front),(rear_radius,rear))],
                       list(collection.children[f"{name} Tread"].objects))
        for obj in collection.children[f"{name} Tread"].objects:
            obj.hide_set(True)
    if doors_only or utility_only:
        return
    # Space the editable collections apart only in the Blender document.
    for i, (name, *_unused) in enumerate(entries):
        for obj in bpy.data.collections[name].all_objects:
            obj.location.x += (i-2)*6.2
    bpy.ops.object.select_all(action="DESELECT")
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type != "VIEW_3D":
                continue
            view = area.spaces.active
            view.shading.color_type = "MATERIAL"
            view.overlay.show_floor = False
            view.region_3d.view_location = (0., 0., .9)
            view.region_3d.view_rotation = Vector((5., 17., -9.)).to_track_quat("-Z", "Y")
            view.region_3d.view_distance = 35.
            view.region_3d.view_perspective = "ORTHO"
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=str(PROJECT / "Art/AuroraIsland/Aurora-Player-Cars.blend"), compress=True)


if __name__ == "__main__":
    main()
