"""Build editable airport/airliner, game exports and repeatable multi-angle reviews.

blender --background --python Tools/Blender/build_aurora_airport.py -- --samples 48
Pass --render-only to re-render the saved .blend without rebuilding the FBXs.
"""
import argparse
import hashlib
import json
import math
from pathlib import Path
import sys

import bmesh
import bpy
from mathutils import Vector
import numpy as np

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.dont_write_bytecode = True
sys.path.insert(0,str(HERE))
import aurora_airport as geo
from aurora_geometry import MeshBuffer, material

ART = ROOT / "Art/AuroraIsland/Airport"
GAME = ROOT / "Assets/05_DiaHinh/AuroraAirport"
SOURCE = ART / "Aurora-Airport.blend"
SPECS = {
    "Airframe": ("EDF2F3",.27,.18), "Wing": ("B8C3CA",.40,.32),
    "Teal": ("087C82",.28,.22), "Navy": ("142D43",.33,.20),
    "Gold": ("D6AE59",.34,.55), "Aluminium": ("B9C6D0",.23,.82),
    "GearSteel": ("85959F",.28,.75), "FrameMetal": ("647985",.41,.62),
    "RoofMetal": ("B8C9CB",.52,.42), "Rubber": ("25292D",.86,0),
    "Seal": ("111B23",.61,0), "PanelSeam": ("7C8B94",.55,.10),
    "WindowRim": ("8799A3",.32,.58), "CabinGlass": ("183749",.13,.42),
    "CockpitGlass": ("142A39",.12,.48), "GlassHighlight": ("365566",.18,.40),
    "FacadeGlass": ("597E91",.16,.45), "Intake": ("52606A",.40,.68),
    "Fan": ("343E46",.40,.55), "Exhaust": ("5F6364",.48,.73),
    "Asphalt": ("42484A",.91,0), "Shoulder": ("656969",.95,0),
    "Concrete": ("A8ABA7",.88,0), "ConcreteAlt": ("9B9F9D",.91,0),
    "TerminalWall": ("C9CECC",.80,.03), "WhitePaint": ("E1E5DD",.72,0),
    "YellowPaint": ("EDBD34",.76,0), "RedPaint": ("BC4C40",.72,0),
    "Red": ("C94335",.44,.05), "Skid": ("33383B",.97,0),
    "SignBlack": ("231D1C",.65,0), "Grass": ("687253",.98,0),
    "NavRed": ("FF3E27",.25,.1,3), "NavGreen": ("3DF199",.25,.1,3),
    "NavWhite": ("FFF2D5",.25,.1,3), "TaxiBlue": ("337EFF",.25,.1,4),
}
PLACEMENTS = [
    ("Runway",(0,0,0),0), ("Apron",(0,0,0),0), ("Terminal",(350,0,0),0),
    ("Tower",(395,140,0),0), ("Hangar",(264,246,0),0),
    ("Service",(323,-105,0),0), ("Facilities",(0,0,0),0),
]


def png(name, pixels, color_space="sRGB"):
    size = pixels.shape[0]
    if color_space == "sRGB":
        pixels = pixels.copy()
        rgb = pixels[:,:,:3]
        pixels[:,:,:3] = np.where(rgb <= .04045,rgb/12.92,((rgb+.055)/1.055)**2.4)
    image = bpy.data.images.new(name,width=size,height=size,alpha=True)
    image.colorspace_settings.name = color_space
    image.pixels.foreach_set(pixels.astype(np.float32).ravel())
    image.filepath_raw = str(GAME / "Textures" / (name+".png"))
    image.file_format = "PNG"
    image.save()
    return image


def textures():
    """Seeded, seamless physical surface maps, shared across the modular kit."""
    rng = np.random.default_rng(32018)
    size = 1024
    yy,xx = np.mgrid[:size,:size].astype(np.float32)/size
    maps = {}
    for name,base,rough,metal,amount in [
        ("Asphalt","42484A",.91,0,.16),("Concrete","A8ABA7",.88,0,.055),
        ("Airframe","EDF2F3",.27,.18,.007),("TerminalWall","C9CECC",.8,.03,.023),
        ("Grass","687253",.98,0,.15),
    ]:
        fine = rng.random((size,size)).astype(np.float32)-.5
        aggregate = rng.random((size//4,size//4)).astype(np.float32)-.5
        aggregate = np.repeat(np.repeat(aggregate,4,0),4,1)
        wave = np.sin(TAU*xx*3+np.sin(TAU*yy*2))*np.cos(TAU*yy*4)
        noise = fine*.65+aggregate*.3+wave*.05
        rgb = np.array([int(base[i:i+2],16)/255 for i in (0,2,4)],dtype=np.float32)
        rgba = np.ones((size,size,4),dtype=np.float32)
        rgba[:,:,:3] = np.clip(rgb[None,None,:]+noise[:,:,None]*amount,0,1)
        albedo = png(name+"_BaseColor",rgba)
        mask = np.zeros_like(rgba)
        mask[:,:,0] = metal
        mask[:,:,3] = np.clip(1-rough+noise*.04,.015,1)
        packed = png(name+"_MetallicSmoothness",mask,"Non-Color")
        normal = np.ones_like(rgba)
        height = fine+aggregate*.2
        normal[:,:,0] = .5+(height-np.roll(height,1,1))*.10
        normal[:,:,1] = .5+(height-np.roll(height,1,0))*.10
        normal[:,:,2] = 1
        norm = png(name+"_Normal",normal,"Non-Color")
        maps[name] = {"albedo":albedo,"mask":packed,"normal":norm}
    return maps


TAU = math.tau


def palette():
    maps = textures()
    manifest = []
    for key,values in SPECS.items():
        mat = material("AA_"+key,*values)
        geo.PALETTE[key] = mat
        entry = dict(name=mat.name,color=values[0],roughness=values[1],metallic=values[2],
                     emission=values[3] if len(values)>3 else 0,texture="")
        source = key if key in maps else "Concrete" if key == "ConcreteAlt" else None
        if source:
            nodes,links = mat.node_tree.nodes,mat.node_tree.links
            bsdf = nodes.get("Principled BSDF")
            tex = nodes.new("ShaderNodeTexImage")
            tex.image = maps[source]["albedo"]
            links.new(tex.outputs["Color"],bsdf.inputs["Base Color"])
            normal_tex = nodes.new("ShaderNodeTexImage")
            normal_tex.image = maps[source]["normal"]
            normal = nodes.new("ShaderNodeNormalMap")
            normal.inputs["Strength"].default_value = .35 if source == "Airframe" else .65
            links.new(normal_tex.outputs["Color"],normal.inputs["Color"])
            links.new(normal.outputs["Normal"],bsdf.inputs["Normal"])
            entry["texture"] = source
        manifest.append(entry)
    return manifest


def collection(name):
    c = bpy.data.collections.new(name)
    bpy.context.scene.collection.children.link(c)
    return c


def sanitize(objects):
    for obj in objects:
        if obj.type != "MESH":
            continue
        bm = bmesh.new()
        bm.from_mesh(obj.data)
        # Preserve intentional single-sided decal/fan/intake winding. Only closed
        # solids have an unambiguous inside/outside for automatic normal repair.
        remaining = set(bm.faces)
        closed = []
        while remaining:
            seed = remaining.pop()
            group,stack,manifold = [seed],[seed],True
            while stack:
                face = stack.pop()
                for edge in face.edges:
                    if len(edge.link_faces) != 2:
                        manifold = False
                    for neighbor in edge.link_faces:
                        if neighbor in remaining:
                            remaining.remove(neighbor)
                            group.append(neighbor)
                            stack.append(neighbor)
            if manifold:
                closed.extend(group)
        bmesh.ops.recalc_face_normals(bm,faces=closed)
        bm.to_mesh(obj.data)
        bm.free()
        obj.data.update()
        # The geometry helper uses metre-based UVs. Reduce repetition to practical physical sizes.
        uv = obj.data.uv_layers.active
        scale = .25 if not obj.name.startswith(("Airframe_","Windows_","LandingGear_")) else .65
        if uv:
            for p in uv.data:
                p.uv *= scale


def metrics(objects, validate=True):
    result = dict(meshes=0,triangles=0,vertices=0,degenerate_faces=0,nonfinite=0,missing_uv=0,
                  invalid_meshes=0,materials=[])
    points,materials = [],set()
    for obj in objects:
        if obj.type != "MESH":
            continue
        data = obj.data
        result["meshes"] += 1
        result["vertices"] += len(data.vertices)
        if validate and data.validate(verbose=False):
            result["invalid_meshes"] += 1
        data.calc_loop_triangles()
        result["triangles"] += len(data.loop_triangles)
        result["degenerate_faces"] += sum(p.area < 1e-10 for p in data.polygons)
        result["missing_uv"] += int(len(data.uv_layers) == 0)
        for v in data.vertices:
            pos = obj.matrix_world @ v.co
            result["nonfinite"] += int(not all(math.isfinite(x) for x in pos))
            points.append(tuple(pos))
        materials.update(m.name for m in data.materials if m)
    if points:
        result["min"] = [round(min(v[i] for v in points),5) for i in range(3)]
        result["max"] = [round(max(v[i] for v in points),5) for i in range(3)]
        result["dimensions_m"] = [round(result["max"][i]-result["min"][i],4) for i in range(3)]
    result["materials"] = sorted(materials)
    errors = {k:result[k] for k in ("degenerate_faces","nonfinite","missing_uv","invalid_meshes") if result[k]}
    if errors:
        raise ValueError("Geometry validation failed: "+str(errors))
    return result


def aircraft_surface_checks(objects):
    """Check single-sided surfaces that can look fine in a two-sided path tracer."""
    windows,fans = 0,0
    for obj in objects:
        for face in obj.data.polygons:
            name = obj.data.materials[face.material_index].name
            if name in ("AA_CabinGlass","AA_CockpitGlass"):
                if face.normal.x*face.center.x <= 0:
                    raise ValueError(f"Inward-facing aircraft glazing: {obj.name}")
                windows += 1
            elif name == "AA_Fan":
                if face.normal.y >= 0:
                    raise ValueError(f"Fan blade faces away from the intake: {obj.name}")
                fans += 1
    if windows < 50 or fans < 100:
        raise ValueError("Missing cabin/cockpit glazing or engine fan surfaces")
    return dict(outward_glazing_faces=windows,forward_fan_faces=fans,passed=True)


def export(name,objects):
    # Axis anchors make Unity placement independent of FBX handedness conventions.
    anchors = []
    owner = objects[0].users_collection[0]
    for key,pos in [("Origin",(0,0,0)),("AxisX",(1,0,0)),("AxisY",(0,1,0)),("AxisZ",(0,0,1))]:
        obj = bpy.data.objects.new(name+"_"+key,None)
        owner.objects.link(obj)
        obj.location = pos
        anchors.append(obj)
    if name == "AA_Airliner":
        for key,pos in [("NoseTip",(0,-18.785,3.43)),("DoorLeft",(-1.98,-13.96,4.22)),
                        ("EngineLeft",(-5.72,-6.6,2.53)),("EngineRight",(5.72,-6.6,2.53))]:
            obj = bpy.data.objects.new("Socket_"+key,None)
            owner.objects.link(obj)
            obj.location = pos
            anchors.append(obj)
    bpy.ops.object.select_all(action="DESELECT")
    for obj in objects+anchors:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]
    path = GAME / "Models" / (name+".fbx")
    bpy.ops.export_scene.fbx(filepath=str(path),use_selection=True,object_types={"MESH","EMPTY"},
        axis_forward="-Z",axis_up="Y",apply_unit_scale=True,apply_scale_options="FBX_SCALE_UNITS",
        use_mesh_modifiers=True,mesh_smooth_type="FACE",add_leaf_bones=False,bake_anim=False,
        path_mode="RELATIVE",use_custom_props=True)
    return dict(file=path.relative_to(ROOT).as_posix(),sha256=hashlib.sha256(path.read_bytes()).hexdigest(),
                bytes=path.stat().st_size)


def roundtrip(path,expected):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=str(ROOT/path),use_anim=False)
    imported = [o for o in bpy.data.objects if o not in before]
    bpy.context.view_layer.update()
    actual = metrics(imported)
    if actual["triangles"] != expected["triangles"]:
        raise ValueError(f"FBX triangle count drift: {path}")
    if any(abs(a-b) > .025 for a,b in zip(actual["dimensions_m"],expected["dimensions_m"])):
        raise ValueError(f"FBX scale drift: {path}: {actual['dimensions_m']}")
    for obj in imported:
        data = obj.data
        bpy.data.objects.remove(obj,do_unlink=True)
        if data and data.users == 0 and isinstance(data,bpy.types.Mesh):
            bpy.data.meshes.remove(data)
    return dict(passed=True,triangles=actual["triangles"],dimensions_m=actual["dimensions_m"])


def scene(name,samples,resolution=(1600,1000)):
    s = bpy.data.scenes.new(name)
    s.render.engine = "CYCLES"
    s.cycles.samples = samples
    s.cycles.use_denoising = True
    s.cycles.max_bounces = 6
    s.render.resolution_x,s.render.resolution_y = resolution
    s.render.resolution_percentage = 100
    s.render.image_settings.file_format = "PNG"
    s.render.film_transparent = False
    s.view_settings.view_transform = "AgX"
    s.view_settings.look = "AgX - Medium High Contrast"
    s.view_settings.exposure = .35
    s.world = bpy.data.worlds.new(name+"_Sky")
    s.world.use_nodes = True
    nodes,links = s.world.node_tree.nodes,s.world.node_tree.links
    sky = nodes.new("ShaderNodeTexSky")
    sky.sky_type = "SINGLE_SCATTERING" if bpy.app.version >= (5,0,0) else "NISHITA"
    sky.sun_elevation,sky.sun_rotation = math.radians(24),math.radians(145)
    sky.sun_disc = False
    sky.altitude,sky.air_density = 80,1
    if hasattr(sky,"aerosol_density"):
        sky.aerosol_density = .65
    else:
        sky.dust_density = .65
    links.new(sky.outputs["Color"],nodes.get("Background").inputs["Color"])
    nodes.get("Background").inputs["Strength"].default_value = .22
    return s


def camera(s,pos,target,lens=45):
    data = bpy.data.cameras.new(s.name+"_Camera")
    obj = bpy.data.objects.new(data.name,data)
    s.collection.objects.link(obj)
    obj.location = pos
    obj.rotation_euler = (Vector(target)-obj.location).to_track_quat("-Z","Y").to_euler()
    data.lens,data.clip_end = lens,12000
    s.camera = obj
    return obj


def light(s):
    data = bpy.data.lights.new(s.name+"_Sun","SUN")
    data.energy,data.angle = 2.0,math.radians(4)
    obj = bpy.data.objects.new(data.name,data)
    s.collection.objects.link(obj)
    obj.rotation_euler = (math.radians(28),math.radians(-23),math.radians(-35))
    return obj


def instance(s,c,pos=(0,0,0),yaw=0,name=None):
    obj = bpy.data.objects.new(name or c.name,None)
    obj.instance_type,obj.instance_collection = "COLLECTION",c
    obj.location = pos
    obj.rotation_euler.z = math.radians(yaw)
    s.collection.objects.link(obj)
    return obj


def previews(assets,samples):
    scenes = []
    # Complete assembly is retained editable in the source.
    overview = scene("01-Airport-Overview",samples,(1800,1100))
    for key,pos,yaw in PLACEMENTS:
        instance(overview,assets[key],pos,yaw)
    for i,y in enumerate((-22.3,25.7,73.7)):
        instance(overview,assets["Airliner"],(290,y,0),90,"Parked_Airliner_"+str(i))
    for y in (-145,145):
        instance(overview,assets["Floodlight"],(316,y,0))
    ground = MeshBuffer(geo.PALETTE)
    ground.box((225,0,-.55),(840,2580,.52),"Grass")
    ground.box((130,0,-1.8),(14000,14000,.12),"Grass")
    geo.mesh("Preview_Only_Landscape",ground,overview.collection)
    camera(overview,(-1550,-2220,1820),(125,0,0),47)
    light(overview)
    scenes.append(overview)
    for name,pos,target,lens in [
        ("02-Terminal-Apron",(-65,-255,76),(290,0,8),49),
        ("03-Airliner-Hero",(247,-82,17),(289,-22,4.5),48),
        ("04-Airliner-Nose-Engine",(331,14,10),(292,-22,3.5),53),
        ("05-Runway-Approach",(-53,-1245,13),(0,-740,1),48),
        ("06-Tower-Hangar",(457,-12,48),(335,173,16),42),
        ("07-Terminal-Landside",(612,-172,49),(432,-5,6),43),
        ("12-Airport-Facilities",(546,-401,85),(330,-170,8),42),
    ]:
        s = scene(name,samples,(1800,1100))
        for obj in overview.objects:
            s.collection.objects.link(obj)
        s.world = overview.world.copy()
        camera(s,pos,target,lens)
        scenes.append(s)
    # Isolated opposite-side review prevents a flattering hero angle from hiding defects.
    for name,pos,target in [
        ("08-Airliner-Side",(72,-2,12),(0,0,4.8)),
        ("09-Airliner-Front",(24,-43,10),(0,-1,4)),
        ("10-Airliner-Rear",(-28,42,13),(0,1,5)),
        ("11-Engine-Gear-Detail",(12,-17,4),(4.1,-5.5,2.5)),
    ]:
        s = scene(name,samples,(1600,1000))
        instance(s,assets["Airliner"])
        b = MeshBuffer(geo.PALETTE)
        b.box((0,0,-.10),(500,500,.19),"Concrete")
        geo.mesh("Review_Only_Ground",b,s.collection)
        camera(s,pos,target,55 if "Detail" not in name else 63)
        light(s)
        scenes.append(s)
    return scenes


def render_device(requested):
    if requested == "CPU":
        return "CPU"
    preferences = bpy.context.preferences.addons["cycles"].preferences
    for backend in ([requested] if requested != "auto" else ["OPTIX","CUDA"]):
        try:
            preferences.compute_device_type = backend
            preferences.get_devices()
            found = [d for d in preferences.devices if d.type == backend]
            if found:
                for d in preferences.devices:
                    d.use = d.type == backend
                print("AIRPORT_RENDER_DEVICE "+backend+" "+found[0].name,flush=True)
                return "GPU"
        except (TypeError,RuntimeError):
            pass
    if requested != "auto":
        raise RuntimeError("Requested render backend unavailable: "+requested)
    return "CPU"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--samples",type=int,default=48)
    parser.add_argument("--render-only",action="store_true")
    parser.add_argument("--no-render",action="store_true")
    parser.add_argument("--views",default="all")
    parser.add_argument("--resolution",type=int,default=100)
    parser.add_argument("--device",choices=("auto","CPU","OPTIX","CUDA"),default="auto")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    for p in (ART,ART/"Preview",GAME/"Models",GAME/"Textures"):
        p.mkdir(parents=True,exist_ok=True)
    if args.render_only:
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
        scenes = [s for s in bpy.data.scenes if s.name[:2].isdigit()]
    else:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.context.preferences.filepaths.save_version = 0
        bpy.context.scene.name = "Source-Asset-Library"
        bpy.context.scene.unit_settings.system = "METRIC"
        bpy.context.scene.unit_settings.scale_length = 1
        for font in (Path("C:/Windows/Fonts/arial.ttf"),Path("C:/Windows/Fonts/dejavusans.ttf")):
            if font.exists():
                bpy.data.fonts.load(str(font))
                break
        material_manifest = palette()
        assets,catalog = {},{}
        for key,builder in [("Runway",geo.runway),("Apron",geo.apron),("Terminal",geo.terminal),
                            ("Tower",geo.tower),("Hangar",geo.hangar),("Service",geo.service),
                            ("Facilities",geo.facilities)]:
            c = collection("AA_"+key)
            objects = builder(c)
            sanitize(objects)
            bpy.context.view_layer.update()
            info = metrics(objects)
            if key == "Facilities":
                markings = next(obj for obj in objects if obj.name == "Airport_Parking_and_Service_Markings")
                if not markings.data.polygons or any(face.normal.z < .99 for face in markings.data.polygons):
                    raise ValueError("Airport pavement markings must face upward in Unity")
            info.update(export("AA_"+key,objects))
            info["roundtrip"] = roundtrip(info["file"],info)
            assets[key],catalog[key] = c,info
            print("AIRPORT_ASSET "+key+" "+json.dumps(info),flush=True)
        c = collection("AA_Airliner")
        all_objects,lods = [],[]
        for level in range(3):
            root,objects = geo.aircraft(c,level)
            sanitize(objects)
            bpy.context.view_layer.update()
            info = metrics(objects)
            if info["triangles"] > (160000,85000,40000)[level]:
                raise ValueError(f"LOD{level} exceeds triangle budget: {info['triangles']}")
            info["level"] = level
            info["single_sided_surface_checks"] = aircraft_surface_checks(objects)
            lods.append(info)
            all_objects.extend([root]+objects)
        info = metrics(all_objects)
        info.update(export("AA_Airliner",all_objects))
        info["roundtrip"] = roundtrip(info["file"],info)
        info["lods"] = lods
        catalog["Airliner"] = info
        for obj in c.objects:
            if obj.name.endswith(("LOD1","LOD2")):
                obj.hide_render = True
                obj.hide_set(True)
        assets["Airliner"] = c
        flood = collection("AA_Floodlight_Instance")
        for obj in assets["Service"].objects:
            if "Floodlight" in obj.name:
                flood.objects.link(obj)
        assets["Floodlight"] = flood
        scenes = previews(assets,args.samples)
        bpy.context.window.scene = scenes[2]
        for screen in bpy.data.screens:
            for area in screen.areas:
                if area.type == "VIEW_3D":
                    area.spaces.active.region_3d.view_perspective = "CAMERA"
                    area.spaces.active.clip_end = 10000
        # FBX roundtrip creates temporary material/image datablocks. Keep only real source users.
        for data in list(bpy.data.materials):
            if data.users == 0:
                bpy.data.materials.remove(data)
        for data in list(bpy.data.images):
            if data.users == 0:
                bpy.data.images.remove(data)
        bpy.ops.wm.save_as_mainfile(filepath=str(SOURCE),compress=True)
        # Pack only after relative disk textures are established; Unity uses the external PNGs.
        bpy.ops.file.pack_all()
        bpy.ops.wm.save_as_mainfile(filepath=str(SOURCE),compress=True)
        manifest = dict(version=1,units="metres",blender_up="Z",blender_forward="-Y",
            fbx_up="Y",fbx_forward="-Z",aircraft_length_m=37.57,aircraft_wingspan_m=35.80,
            runway_length_m=2200,runway_width_m=45,original_geometry=True,
            assets=catalog,materials=material_manifest,
            placements=[dict(asset=k,position=list(p),yaw=y) for k,p,y in PLACEMENTS],
            parked_aircraft=[dict(position=[290,y,0],yaw=90) for y in (-22.3,25.7,73.7)],
            references=["https://www.aircraft.airbus.com/en/aircraft/a320-family/a320neo",
                "https://www.faa.gov/air_traffic/publications/aim_html/chap2_section_3.html"],
            limitations=["Original A320-class exterior, not an engineering replica or flight-simulator cockpit.",
                "Unity places the airport into its island scene using the metre-scale kit and purpose-built access road.",
                "Preview landscape is not included in FBX exports."])
        (ART/"Airport-Catalog.json").write_text(json.dumps(manifest,ensure_ascii=False,indent=2),encoding="utf-8")
        (GAME/"Airport-Manifest.json").write_text(json.dumps(manifest,ensure_ascii=False,indent=2),encoding="utf-8")
        print("AIRPORT_BUILD_PASS",flush=True)
    if not args.no_render:
        available = {s.name[:2] for s in bpy.data.scenes if s.name[:2].isdigit()}
        views = available if args.views == "all" else {v.strip().zfill(2) for v in args.views.split(",")}
        if not views or views-available:
            parser.error("Unknown preview views: "+", ".join(sorted(views-available))+
                         ". Use a quoted comma-separated list, for example --views '01,02,07'.")
        device = render_device(args.device)
        # Reacquire scene IDs after save/packing; do not retain stale RNA proxies.
        for name in sorted(s.name for s in bpy.data.scenes if s.name[:2].isdigit()):
            if name[:2] not in views:
                continue
            s = bpy.data.scenes[name]
            s.cycles.samples = args.samples
            s.cycles.device = device
            s.render.resolution_percentage = args.resolution
            s.render.filepath = str(ART/"Preview"/(s.name+".png"))
            bpy.ops.render.render(write_still=True,scene=s.name)
            print("AIRPORT_RENDER_PASS "+s.name,flush=True)


if __name__ == "__main__":
    main()
