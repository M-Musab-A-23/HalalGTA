"""Create the original vehicle and streetscape models, then export Unity FBX files."""
import math
import os
import sys
import bpy

root = os.path.abspath(sys.argv[sys.argv.index("--") + 1])
bpy.ops.wm.read_factory_settings(use_empty=True)

def material(name, rgb, metal=0, roughness=.48):
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = (*rgb, 1)
    mat.use_nodes = True
    shader = mat.node_tree.nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = (*rgb, 1)
    shader.inputs["Metallic"].default_value = metal
    shader.inputs["Roughness"].default_value = roughness
    return mat

paint = material("Kestrel teal", (.035,.52,.44), .32, .25)
dark = material("Basalt trim", (.022,.034,.037))
glass = material("Blue smoke glazing", (.10,.24,.31), .42, .18)
tire = material("Rubber tread", (.027,.03,.031))
silver = material("Machined alloy", (.55,.66,.65), .65, .25)
white = material("Ivory LEDs", (.91,.98,.83))
red = material("Ruby tail lights", (.82,.055,.042))
bark = material("Warm bark", (.25,.16,.09))
greens = [material("Canopy " + str(i), col) for i, col in enumerate(
    [(.21,.38,.16), (.28,.47,.18), (.36,.52,.20), (.43,.57,.23)])]
cream = material("Limestone", (.78,.72,.57))
green = material("Pavilion teal", (.04,.29,.25))
wood = material("Cedar", (.52,.29,.13))

def group(name):
    col = bpy.data.collections.new(name)
    bpy.context.scene.collection.children.link(col)
    return col

def finish(obj, col, name, mat, bevel=0, smooth=False):
    obj.name = name
    for source in list(obj.users_collection):
        source.objects.unlink(obj)
    col.objects.link(obj)
    obj.data.materials.append(mat)
    if smooth:
        for poly in obj.data.polygons:
            poly.use_smooth = True
    if bevel:
        mod = obj.modifiers.new("Rounded edges", "BEVEL")
        mod.width = bevel
        mod.segments = 3
        obj.modifiers.new("Face normals", "WEIGHTED_NORMAL")
    return obj

def box(col, name, pos, dims, mat, bevel=.035):
    bpy.ops.mesh.primitive_cube_add(size=1, location=pos)
    obj = bpy.context.object
    obj.dimensions = dims
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    return finish(obj, col, name, mat, bevel)

def mesh(col, name, vertices, faces, mat, bevel=0):
    data = bpy.data.meshes.new(name)
    data.from_pydata(vertices, [], faces)
    data.update()
    obj = bpy.data.objects.new(name, data)
    col.objects.link(obj)
    return finish(obj, col, name, mat, bevel)

def loft(col, name, rings, mat, bevel):
    faces = [tuple(range(3,-1,-1))]
    for i in range(len(rings)-1):
        for j in range(4):
            k = (j + 1) % 4
            faces.append((4*i+j, 4*i+k, 4*(i+1)+k, 4*(i+1)+j))
    last = 4*(len(rings)-1)
    faces.append(tuple(range(last,last+4)))
    return mesh(col, name, [v for ring in rings for v in ring], faces, mat, bevel)

def section(y, width, lower, upper, top_width):
    return [(-width,y,lower), (-top_width,y,upper), (top_width,y,upper), (width,y,lower)]

car = group("Kestrel S1")
loft(car, "Sculpted body", [section(y,w,l,h,t) for y,w,l,h,t in [
    (-2.24,.83,.49,.78,.75),(-1.76,.97,.43,.96,.91),(-.70,.98,.43,1.00,.94),
    (.75,.98,.43,.99,.94),(1.56,.97,.44,.92,.91),(2.19,.86,.49,.77,.80)]], paint, .085)
loft(car, "Panoramic cabin", [section(y,w,l,h,t) for y,w,l,h,t in [
    (-1.49,.78,.88,.99,.77),(-.76,.83,.95,1.50,.71),(.48,.83,.96,1.52,.70),
    (1.23,.81,.94,1.04,.78)]], glass, .055)
loft(car, "Floating roof", [section(y,w,l,h,t) for y,w,l,h,t in [
    (-.83,.69,1.455,1.50,.68),(-.68,.73,1.46,1.55,.69),(.41,.72,1.46,1.56,.68),
    (.61,.67,1.44,1.52,.65)]], dark, .029)

for s in [-1,1]:
    box(car, "Sill trim", (s*.94,0,.45), (.15,2.42,.11), dark)
    box(car, "Mirror housing", (s*.96,.61,1.14), (.26,.30,.14), paint, .053)
    box(car, "Door pull", (s*.962,-.29,1.006), (.025,.23,.036), silver, .012)
    box(car, "Headlamp", (s*.62,2.095,.767), (.54,.19,.105), white, .027)
    box(car, "Tail lamp", (s*.64,-2.16,.75), (.42,.17,.095), red, .025)

box(car, "Front intake", (0,2.164,.59), (1.31,.17,.16), dark, .054)
box(car, "Rear diffuser", (0,-2.148,.53), (1.53,.19,.14), dark, .04)
box(car, "Rear registration plate", (0,-2.243,.67), (.44,.018,.13), white, .018)
box(car, "FrontMarker", (0,2.226,.749), (.15,.025,.06), silver, .014)

def cyl(col, name, loc, radius, depth, mat, axle=False):
    bpy.ops.mesh.primitive_cylinder_add(vertices=32, radius=radius, depth=depth, location=loc)
    obj = bpy.context.object
    if axle:
        obj.rotation_euler.y = math.pi / 2
    return finish(obj, col, name, mat, .028, True)

for x, side in [(-.93,"L"),(.93,"R")]:
    for y, end in [(1.36,"F"),(-1.36,"B")]:
        wheel = cyl(car, "Wheel_" + end + side, (x,y,.36), .365,.27,tire,True)
        sign = math.copysign(1,x)
        rim = cyl(car, "Alloy face", (x+sign*.127,y,.36),.255,.045,silver,True)
        hub = cyl(car, "Hub center", (x+sign*.153,y,.36),.079,.023,dark,True)
        for child in [rim,hub]:
            world = child.matrix_world.copy()
            child.parent = wheel
            child.matrix_world = world
        for i in range(5):
            a = i*math.tau/5
            spoke = box(car, "Wheel spoke", (x+sign*.15,y+math.sin(a)*.16,.36+math.cos(a)*.16),
                        (.025,.037,.17),dark,.009)
            spoke.rotation_euler.x = -a
            bpy.context.view_layer.update()
            world = spoke.matrix_world.copy()
            spoke.parent = wheel
            spoke.matrix_world = world

tree = group("Sheesham tree")
cyl(tree, "Trunk", (0,0,1.45),.19,2.9,bark)
for i,(x,y,z,sx,sy,sz) in enumerate([
    (0,0,3.42,1.65,1.42,1.62),(-1,.2,3,1.20,1.13,1.14),
    (1.02,-.28,3.28,1.14,1.27,1.19),(.3,.86,3.55,1.22,1.14,1.36),
    (-.45,-.8,3.72,1.12,1.17,1.26)]):
    bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=2, radius=1, location=(x,y,z))
    obj = bpy.context.object
    obj.scale = (sx,sy,sz)
    obj.rotation_euler.z = i*.71
    finish(obj,tree,"Crown",greens[i%4])

shelter = group("Courier pavilion")
box(shelter,"Stone plinth",(0,0,.12),(5.7,3.35,.24),cream)
for x in [-2.45,2.45]:
    for y in [-1.22,1.22]:
        box(shelter,"Square post",(x,y,1.48),(.18,.18,2.52),green)
box(shelter,"Canopy",(0,0,2.76),(5.85,3.45,.24),green,.08)
box(shelter,"Canopy cap",(0,0,2.90),(5.50,3.14,.09),cream)
box(shelter,"Back screen",(0,-1.16,1.52),(4.74,.22,2.14),cream)
for x in [-1.75,-1.25,-.75,-.25,.25,.75,1.25,1.75]:
    box(shelter,"Screen batten",(x,-1.025,1.54),(.075,.11,1.98),wood,.014)
box(shelter,"Bench",(0,-.64,.69),(3.84,.65,.12),wood)

bpy.ops.wm.save_as_mainfile(filepath=os.path.join(root,"Blender","MargallaDrive.blend"))
for collection, name in [(car,"KestrelS1"),(tree,"Sheesham"),(shelter,"CourierPavilion")]:
    bpy.ops.object.select_all(action="DESELECT")
    for obj in collection.objects:
        obj.select_set(True)
    bpy.ops.export_scene.fbx(filepath=os.path.join(root,"Assets","Art",name+".fbx"),
                            use_selection=True, axis_forward="-Z", axis_up="Y",
                            add_leaf_bones=False, bake_anim=False)
