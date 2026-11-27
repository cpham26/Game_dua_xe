"""Three original Aurora characters with an A-pose humanoid armature."""

import math

import bpy
from mathutils import Vector


ROLES = {
    "local": dict(skin="skin_bronze", top="polo", pants="denim_dark", hair="hair", height=1.0, build=1.0),
    "visitor": dict(skin="skin_warm", top="jacket", pants="denim", hair="hair_brown", height=.95, build=.92),
    "marshal": dict(skin="skin_deep", top="uniform", pants="uniform", hair="hair", height=1.04, build=1.05),
}


def hair_cap(mesh, key, bob=False):
    sides, rings = 28, 7
    perimeter = []
    for step in range(rings):
        for i in range(sides):
            phi = math.tau * i / sides
            front = max(0, -math.sin(phi))
            fringe = (-.95 if bob else -.66) + front * (1.18 if bob else .94)
            fringe += .09 * math.cos(phi * 3 + .5)
            angle = fringe + (math.pi / 2 - fringe) * step / rings
            spread = math.cos(angle)
            perimeter.append((.083 * spread * math.cos(phi),
                              .009 + .093 * spread * math.sin(phi),
                              1.599 + .118 * math.sin(angle)))
    top = len(perimeter)
    perimeter.append((0, .009, 1.717))
    faces = [(base + i, base + (i + 1) % sides, base + sides + (i + 1) % sides, base + sides + i)
             for base in range(0, (rings - 1) * sides, sides) for i in range(sides)]
    last = (rings - 1) * sides
    faces.extend((last + i, last + (i + 1) % sides, top) for i in range(sides))
    mesh.add(perimeter, faces, key, True, "Head")


def face(mesh, variant):
    style = ROLES[variant]
    skin = style["skin"]
    mesh.tube((0, .009, 1.34), (0, .005, 1.49), .041, skin, .037, 14, "Neck")
    mesh.loft([(0, -.006, 1.463, .030, .036), (0, -.006, 1.482, .049, .055),
               (0, 0, 1.527, .067, .072), (0, .005, 1.574, .074, .076),
               (0, .008, 1.621, .075, .078), (0, .010, 1.661, .053, .059),
               (0, .010, 1.686, .018, .024)], skin, 24, "Head")
    for side in (-1, 1):
        x = side * .027
        mesh.ellipsoid((side * .074, .002, 1.559), (.013, .017, .025), skin, 10, 6, "Head")
        mesh.ellipsoid((side * .080, -.010, 1.558), (.006, .005, .012),
                       "skin_shadow" if variant != "marshal" else skin, 8, 5, "Head")
        mesh.ellipsoid((x, -.063, 1.581), (.017, .010, .008), "eye_white", 12, 6, "Head")
        mesh.ellipsoid((x, -.073, 1.581), (.006, .004, .006), "iris", 10, 6, "Head")
        mesh.ellipsoid((x + .002, -.0761, 1.584), (.0018, .0018, .0018), "eye_white", 6, 4, "Head")
        mesh.tube((x - .016, -.065, 1.594), (x + .015, -.065, 1.597 + side * .002),
                  .0035, style["hair"], .0026, 7, "Head")
    mesh.ellipsoid((0, -.065, 1.558), (.014, .021, .020), skin, 12, 7, "Head")
    mesh.ellipsoid((0, -.079, 1.548), (.016, .013, .010), skin, 14, 7, "Head")
    smile = 1.518 if variant == "visitor" else 1.514
    mesh.tube((-.014, -.063, smile), (0, -.072, 1.511), .0019, "mouth", sides=7, bone="Head")
    mesh.tube((0, -.072, 1.511), (.014, -.063, smile), .0019, "mouth", sides=7, bone="Head")

    hair_cap(mesh, style["hair"], variant == "visitor")
    if variant == "visitor":
        for side in (-1, 1):
            mesh.ellipsoid((side * .058, .025, 1.548), (.030, .060, .059), style["hair"], 13, 9, "Head")
            mesh.ellipsoid((side * .075, -.012, 1.529), (.006, .006, .009), "gold_trim", 8, 6, "Head")
    if variant == "local":
        mesh.ellipsoid((-.027, -.011, 1.677), (.056, .076, .036), style["hair"], 15, 8, "Head")
    if variant == "marshal":
        mesh.loft([(0, .005, 1.643, .083, .085), (0, .008, 1.677, .083, .085),
                   (0, .019, 1.721, .056, .060), (0, .019, 1.735, .015, .022)], "dark", 22, "Head")
        mesh.ellipsoid((0, -.088, 1.649), (.076, .066, .006), "dark", 18, 7, "Head")
        mesh.box((0, -.071, 1.683), (.044, .012, .022), "hi_vis", .003, "Head")
        mesh.text("A", (0, -.079, 1.675), .019, "dark", "Head")


def upper_body(mesh, variant):
    style = ROLES[variant]
    skin, top, trouser = style["skin"], style["top"], style["pants"]
    mesh.loft([(0, .009, .851, .124, .076), (0, .011, .906, .137, .088),
               (0, .012, .978, .116, .073)], trouser, 20, "Hips")
    mesh.loft([(0, .012, .939, .135, .088), (0, .006, 1.017, .128, .078),
               (0, .001, 1.109, .144, .086), (0, .004, 1.158, .153, .094),
               (0, .004, 1.219, .167, .101),
               (0, .011, 1.308, .182, .091), (0, .012, 1.36, .137, .072),
               (0, .014, 1.385, .070, .052)], top, 24,
              skin=([{"Spine": 1.0}] * 3 + [{"Spine": .43, "Chest": .57}] + [{"Chest": 1.0}] * 4))
    mesh.loft([(0, .009, 1.356, .069, .058), (0, .009, 1.386, .059, .052)],
              "cotton" if variant == "visitor" else "dark", 15, "Chest")

    if variant == "local":
        for side in (-1, 1):
            mesh.polygon([(0, -.046, 1.375), (side * .067, -.060, 1.377),
                          (side * .041, -.082, 1.310), (side * .013, -.087, 1.33)],
                         "cotton", "Chest", two_sided=True)
        mesh.box((0, -.094, 1.285), (.017, .014, .101), "polo", .004, "Chest")
        for z in (1.273, 1.308):
            mesh.ellipsoid((0, -.103, z), (.0037, .0027, .0037), "cotton", 7, 5, "Chest")
        mesh.box((.095, -.083, 1.244), (.047, .014, .030), "plaster_teal", .003, "Chest")
    elif variant == "visitor":
        mesh.polygon([(-.041, -.067, 1.376), (.041, -.067, 1.376),
                      (.029, -.098, 1.219), (-.036, -.098, 1.219)],
                     "cotton", "Chest", two_sided=True)
        mesh.tube((0, -.088, 1.152), (0, -.102, 1.228), .0035, "hardware", sides=7, bone="Chest")
        for side in (-1, 1):
            mesh.tube((side * .048, -.068, 1.363), (side * .040, -.097, 1.234),
                      .006, "plaster_peach", sides=7, bone="Chest")
            mesh.box((side * .085, -.075, 1.055), (.070, .012, .052), "plaster_peach", .007, "Spine")
    else:
        mesh.loft([(0, .008, .985, .134, .092), (0, .006, 1.073, .146, .099),
                   (0, .004, 1.155, .163, .106)], "hi_vis", 24, "Spine")
        for side in (-1, 1):
            mesh.polygon([(side * x, y - .013, z) for x, y, z in ((.009, -.093, 1.148), (.151, -.044, 1.148),
                         (.161, -.045, 1.296), (.120, -.048, 1.354), (.070, -.049, 1.352),
                         (.036, -.086, 1.268), (.009, -.106, 1.238))],
                         "hi_vis", "Chest", two_sided=True)
            for z, radius_x, radius_y in ((1.035, .145, .101), (1.111, .160, .109)):
                for i in range(7):
                    a, b = (.094 + 1.07 * i / 7, .094 + 1.07 * (i + 1) / 7)
                    edge = [(side * radius_x * math.sin(angle), .005 - radius_y * math.cos(angle))
                            for angle in (a, b)]
                    x0, y0 = edge[0]
                    x1, y1 = edge[1]
                    band = [(x0, y0, z - .013), (x1, y1, z - .013),
                            (x1, y1, z + .013), (x0, y0, z + .013)]
                    mesh.polygon(band if side > 0 else list(reversed(band)), "reflective", "Spine")
        mesh.tube((0, -.087, .988), (0, -.104, 1.15), .0065, "uniform", sides=7, bone="Spine")
        mesh.box((-.085, -.111, 1.240), (.057, .031, .111), "dark", .008, "Chest")
        mesh.tube((-.084, -.110, 1.277), (-.084, -.110, 1.351), .005, "dark", sides=6, bone="Chest")
        mesh.box((.089, -.096, 1.246), (.080, .011, .037), "dark", .004, "Chest")
        mesh.text("PIT", (.089, -.104, 1.236), .022, "white", "Chest")

    for side, hand in ((-1, "Right"), (1, "Left")):
        shoulder = Vector((side * .164, .013, 1.321))
        elbow = Vector((side * .299, .003, 1.164))
        wrist = Vector((side * .393, -.021, .997))
        forearm = wrist - elbow
        upper_bone, lower_bone = hand + "UpperArm", hand + "LowerArm"
        mesh.ellipsoid(shoulder, (.065, .059, .065), top, 13, 8, upper_bone)
        if variant == "visitor":
            mesh.tube(shoulder, elbow, .061, top, .047, 14, upper_bone)
            mesh.ellipsoid(elbow, (.046, .045, .050), top, 12, 8, lower_bone)
            mesh.tube(elbow, wrist, .045, top, .031, 14, lower_bone)
            mesh.tube(wrist - forearm * .10, wrist, .034, "plaster_peach", .033, 12, lower_bone)
        else:
            cuff = shoulder.lerp(elbow, .57 if variant == "local" else .75)
            mesh.tube(shoulder, cuff, .063, top, .051, 13, upper_bone)
            mesh.tube(cuff, elbow, .045, skin, .041, 12, upper_bone)
            mesh.ellipsoid(elbow, (.041, .041, .043), skin, 12, 8, lower_bone)
            mesh.tube(elbow, wrist, .041, skin, .028, 13, lower_bone)
        palm = wrist + forearm.normalized() * .035
        mesh.ellipsoid(palm, (.034, .022, .048), skin, 12, 8, hand + "Hand")
        mesh.ellipsoid((palm.x - side * .020, palm.y - .013, palm.z + .01),
                       (.015, .011, .024), skin, 9, 6, hand + "Hand")


def lower_body(mesh, variant):
    trouser = ROLES[variant]["pants"]
    for side, hand in ((-1, "Right"), (1, "Left")):
        hip = (side * .077, .013, .903)
        knee = (side * .098, -.008, .498)
        ankle = (side * .116, .006, .115)
        thigh, calf, foot = hand + "UpperLeg", hand + "LowerLeg", hand + "Foot"
        mesh.ellipsoid(hip, (.080, .077, .084), trouser, 14, 8, thigh)
        mesh.loft([(ankle[0], ankle[1], .105, .042, .049), (side * .109, .009, .253, .047, .052),
                   (side * .104, .005, .405, .055, .052), (knee[0], knee[1], .498, .058, .058),
                   (side * .094, .001, .587, .062, .059), (side * .087, .006, .717, .073, .071),
                   (hip[0], hip[1], .90, .078, .077)],
                  trouser, 18, skin=[{calf: 1.0}] * 3 + [{calf: .50, thigh: .50}] + [{thigh: 1.0}] * 3)
        mesh.tube((ankle[0], ankle[1], .092), (ankle[0], ankle[1], .131),
                  .045, "denim_dark" if variant != "marshal" else "hardware", .045, 13, calf)
        shoe = "dark" if variant == "marshal" else "sneaker"
        sole = "hardware" if variant == "marshal" else "sole"
        mesh.box((ankle[0], -.044, .017), (.096, .218, .034), sole, .012, foot)
        mesh.ellipsoid((ankle[0], -.043, .060), (.048, .113, .048), shoe, 16, 8, foot)
        mesh.ellipsoid((ankle[0], .013, .084), (.045, .053, .044), shoe, 12, 7, foot)
        for i in range(4):
            mesh.box((ankle[0], -.051 - .015 * i, .102 - .0055 * i),
                     (.051, .005, .0045), sole, .001, foot)
        if variant == "marshal":
            mesh.tube((knee[0], -.008, .402), (knee[0], -.008, .423), .059,
                      "reflective", .059, 14, calf)


def create_person(mesh, variant, collection, label, separate_head=False, outfit=None, detail="realistic"):
    head_mesh = type(mesh)(mesh.palette) if separate_head else mesh
    for buffer in (mesh, head_mesh):
        buffer.character_label = label
        buffer.is_driver = separate_head
    if detail == "realistic":
        from aurora_realistic_heads import build_head
        from aurora_realistic_outfits import build_upper_body, build_lower_body
        build_head(head_mesh, variant)
        build_upper_body(mesh, variant)
        build_lower_body(mesh, variant)
    elif detail == "classic":
        face(head_mesh, variant)
        upper_body(mesh, variant)
        lower_body(mesh, variant)
    else:
        raise ValueError("Unknown Aurora character detail: " + detail)
    if outfit:
        outfit(mesh)
    style = ROLES[variant]

    def scaled(point):
        x, y, z = point
        return x * style["build"], y * style["build"], z * style["height"]

    mesh.vertices = [scaled(vertex) for vertex in mesh.vertices]
    character = mesh.finish(label + " · Mesh", collection)
    for name, targets in getattr(mesh, "hand_grip_targets", {}).items():
        if character.data.shape_keys is None:
            character.shape_key_add(name="Basis", from_mix=False)
        grip = character.shape_key_add(name=name, from_mix=False)
        grip.value = 0.0
        for index, point in targets.items():
            grip.data[index].co = scaled(point)
    if separate_head:
        head_mesh.vertices = [scaled(vertex) for vertex in head_mesh.vertices]
        head = head_mesh.finish("DriverHead", collection)
    data = bpy.data.armatures.new(label + " · Humanoid")
    rig = bpy.data.objects.new(label + " · Rig", data)
    collection.objects.link(rig)
    bpy.context.view_layer.objects.active = rig
    rig.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")

    def bone(name, head, tail, parent=None, connected=False):
        joint = data.edit_bones.new(name)
        joint.head = scaled(head)
        joint.tail = scaled(tail)
        if parent:
            joint.parent = data.edit_bones[parent]
            joint.use_connect = connected
        return joint

    bone("Hips", (0, .011, .893), (0, .012, .971))
    bone("Spine", (0, .012, .971), (0, .010, 1.145), "Hips", True)
    bone("Chest", (0, .010, 1.145), (0, .011, 1.363), "Spine", True)
    bone("Neck", (0, .011, 1.363), (0, .005, 1.467), "Chest", True)
    bone("Head", (0, .005, 1.467), (0, .005, 1.718), "Neck", True)
    for side, hand in ((-1, "Right"), (1, "Left")):
        shoulder, elbow, wrist = (side * .164, .013, 1.321), (side * .299, .003, 1.164), (side * .393, -.021, .997)
        hip, knee, ankle = (side * .077, .013, .903), (side * .098, -.008, .498), (side * .116, .006, .115)
        bone(hand + "Shoulder", (side * .042, .011, 1.322), shoulder, "Chest")
        bone(hand + "UpperArm", shoulder, elbow, hand + "Shoulder", True)
        bone(hand + "LowerArm", elbow, wrist, hand + "UpperArm", True)
        bone(hand + "Hand", wrist, (side * .423, -.035, .937), hand + "LowerArm", True)
        bone(hand + "UpperLeg", hip, knee, "Hips")
        bone(hand + "LowerLeg", knee, ankle, hand + "UpperLeg", True)
        bone(hand + "Foot", ankle, (side * .116, -.101, .046), hand + "LowerLeg", True)
        bone(hand + "Toes", (side * .116, -.101, .046), (side * .116, -.151, .040), hand + "Foot", True)
    bpy.ops.object.mode_set(mode="OBJECT")
    rig.select_set(False)
    rig.show_in_front = True
    rig.hide_render = True
    data.display_type = "OCTAHEDRAL"
    for part in (character, head) if separate_head else (character,):
        modifier = part.modifiers.new("Humanoid skin", "ARMATURE")
        modifier.object = rig
        part.parent = rig
    return character, rig
