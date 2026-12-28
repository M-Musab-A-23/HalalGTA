"""Mehran Motors Sawari: fictional three-wheeled auto rickshaw.

Proportions of the CNG rickshaws common in Pakistani cities: 2.70 m long, 1.30 m wide,
1.76 m tall, 1.95 m wheelbase, 4.00-8 tyres, one front wheel steered by handlebars, driver on a
narrow front seat, a bench for three behind, black hood, open sides.
Run:  blender -b --python Tools/vehicles/car_sawari.py
"""
import importlib
import math
import os
import sys
import bmesh
import bpy
from mathutils import Matrix, Vector

ROOT = r"D:/HalalGTA"
sys.path.insert(0, os.path.join(ROOT, "Tools", "vehicles"))
import vkit_materials, vkit_parts, vkit_stage, vkit_body, vkit_rider
for m in (vkit_materials, vkit_parts, vkit_stage, vkit_body, vkit_rider):
    importlib.reload(m)
P, B = vkit_parts, vkit_body

NAME = "Sawari"
vkit_stage.clear_scene()
mats = vkit_materials.library()
paint = vkit_materials.car_paint("Paint Sawari green", (0.02, 0.22, 0.10), metallic=0.1)
stripe = vkit_materials.simple("Sawari cream stripe", (0.85, 0.72, 0.36), 0.0, 0.4)
hood = vkit_materials.simple("Sawari hood canvas", (0.035, 0.035, 0.04), 0.0, 0.85)
col = bpy.data.collections.new(NAME)
bpy.context.scene.collection.children.link(col)
root = bpy.data.objects.new(NAME, None)
col.objects.link(root)
parts = []


def rbox(name, center, size, mat, bev=0.02, seg=2, pitch=0.0):
    bm = bmesh.new()
    P.add_box(bm, Vector((0, 0, 0)), size)
    o = P.new_object(name, bm, col, [mat])
    o.location = center
    o.rotation_euler.x = math.radians(pitch)
    P.bevel(o, bev, seg)
    parts.append(o)
    return o


def tube(name, a, b, r, mat):
    a, b = Vector(a), Vector(b)
    bm = bmesh.new()
    vs = P.add_cylinder(bm, Vector((0, 0, 0)), r, (b - a).length, 12, 0, "Z")
    bmesh.ops.transform(bm, matrix=Matrix.Translation((a + b) / 2) @ (b - a).to_track_quat("Z", "Y").to_matrix().to_4x4(), verts=vs)
    o = P.new_object(name, bm, col, [mat])
    P.smooth(o, 40)
    parts.append(o)
    return o


# ------------------------------------------------------------- body: nose, floor, rear box
AXLE_F, AXLE_R, TRACK = 0.98, -0.97, 0.54
tyre_w, aspect, rim_in = 100, 98, 8
ro = rim_in * 0.0254 / 2 + tyre_w / 1000 * aspect / 100

nose = B.loft("Nose", col, [dict(y=0.46, hw=0.60, zb=0.34, zt=0.98), dict(y=0.62, hw=0.58, zb=0.36, zt=0.98),
                            dict(y=0.86, hw=0.45, zb=0.44, zt=0.95), dict(y=1.06, hw=0.30, zb=0.50, zt=0.90),
                            dict(y=1.14, hw=0.20, zb=0.56, zt=0.84)],
              [paint, mats["underbody"]], n=64, exponent=4.0, step=0.02)
B.assign(nose, lambda c, n: 1 if n.z < -0.6 else None)
floor = B.loft("FloorPan", col, [dict(y=-0.62, hw=0.61, zb=0.30, zt=0.40), dict(y=0.50, hw=0.61, zb=0.30, zt=0.40)],
               [paint, mats["interior_plastic"]], n=48, exponent=8.0, step=0.05)
B.assign(floor, lambda c, n: 1 if n.z > 0.6 else None)
rear = B.loft("Body", col, [dict(y=-1.33, hw=0.60, zb=0.36, zt=0.94), dict(y=-1.30, hw=0.64, zb=0.32, zt=0.96),
                            dict(y=-0.62, hw=0.65, zb=0.30, zt=0.96), dict(y=-0.56, hw=0.63, zb=0.31, zt=0.90)],
              [paint, mats["underbody"], stripe], n=72, exponent=6.0, step=0.025)
B.assign(rear, lambda c, n: 1 if n.z < -0.6 else 2 if 0.76 < c.z < 0.82 and abs(n.x) > 0.3 else None)
parts += [nose, floor, rear]
for sx in (-1, 1):                                          # low side sills between nose and rear box
    rbox("Sill", (sx * 0.605, -0.04, 0.44), (0.04, 1.12, 0.12), paint, 0.012)

# ------------------------------------------------------------- wheels
parts += B.cut_arches(rear, [AXLE_R], 0.65, 0.245, ro + 0.02, mats["underbody"], col, min_z=0.31)
wheels = []
for tag, x, y in (("F", 0.0, AXLE_F), ("RL", -TRACK, AXLE_R), ("RR", TRACK, AXLE_R)):
    w, cal, _ = P.wheel_assembly("Wheel_" + tag, col, mats, tyre_w, aspect, rim_in, 2.6, "steel")
    for o in (w, cal):
        o.location = (x, y, ro)
        o.rotation_euler.z = math.pi if x < 0 else 0
        o.parent = root
    wheels.append(w)
    parts.append(cal)
# front fork, axle and mudguard
for sx in (-1, 1):
    tube("Fork", (sx * 0.075, AXLE_F, ro), (sx * 0.075, AXLE_F - 0.12, 0.62), 0.016, mats["steel_wheel"])
tube("Axle", (-0.09, AXLE_F, ro), (0.09, AXLE_F, ro), 0.012, mats["steel_wheel"])
bm = bmesh.new()
rows = []
for i in range(17):
    a = math.radians(15 + 150 * i / 16)
    rows.append([bm.verts.new((x, AXLE_F + (ro + 0.035 - dz) * math.cos(a), ro + (ro + 0.035 - dz) * math.sin(a)))
                 for x, dz in ((-0.075, 0.03), (-0.06, 0.0), (0.06, 0.0), (0.075, 0.03))])
for r0, r1 in zip(rows, rows[1:]):
    for k in range(3):
        bm.faces.new((r0[k], r0[k + 1], r1[k + 1], r1[k]))
bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
guard = P.new_object("Mudguard", bm, col, [paint])
guard.modifiers.new("Solid", "SOLIDIFY").thickness = 0.006
P.smooth(guard, 40)
parts.append(guard)

# ------------------------------------------------------------- windscreen, hood, frame
A0, A1 = Vector((0.55, 0.60, 0.95)), Vector((0.55, 0.42, 1.64))      # windscreen pillar foot / head
pitch = math.degrees(math.atan2(A0.y - A1.y, A1.z - A0.z))
mid, height = (A0 + A1) / 2, (A1 - A0).length
rbox("Windscreen", (0, mid.y, mid.z), (1.08, 0.008, height - 0.05), mats["glass"], 0.002, 1, pitch)
for sx in (-1, 1):
    tube("PillarA", (sx * A0.x, A0.y, A0.z - 0.03), (sx * A1.x, A1.y, A1.z + 0.02), 0.018, mats["trim"])
    tube("PillarB", (sx * 0.60, -0.10, 0.42), (sx * 0.59, -0.10, 1.66), 0.015, mats["trim"])
    tube("PillarC", (sx * 0.62, -0.62, 0.90), (sx * 0.60, -0.62, 1.66), 0.015, mats["trim"])
    rbox("HoodSide", (sx * 0.615, -0.94, 1.30), (0.018, 0.66, 0.74), hood, 0.006, 1)
    rbox("GrabRail", (sx * 0.60, -0.36, 0.86), (0.02, 0.50, 0.02), mats["chrome"], 0.006)
rbox("WindscreenFoot", (0, A0.y, A0.z), (1.12, 0.04, 0.03), mats["trim"], 0.008)
rbox("WindscreenHead", (0, A1.y, A1.z), (1.12, 0.04, 0.03), mats["trim"], 0.008)
roof = B.loft("HoodRoof", col, [dict(y=-1.30, hw=0.60, zb=1.58, zt=1.70), dict(y=-1.24, hw=0.635, zb=1.60, zt=1.75),
                                dict(y=0.30, hw=0.635, zb=1.62, zt=1.76), dict(y=0.52, hw=0.62, zb=1.63, zt=1.72),
                                dict(y=0.56, hw=0.60, zb=1.64, zt=1.69)], [hood], n=48, exponent=5.0, step=0.04)
parts.append(roof)
rbox("HoodBack", (0, -1.275, 1.30), (1.24, 0.018, 0.74), hood, 0.006, 1)
rbox("HoodWindow", (0, -1.287, 1.36), (0.62, 0.008, 0.26), mats["glass_tint"], 0.004, 1)
rbox("Partition", (0, -0.12, 0.72), (1.18, 0.02, 0.44), paint, 0.008)
tube("PartitionRail", (-0.60, -0.12, 0.96), (0.60, -0.12, 0.96), 0.014, mats["chrome"])

# ------------------------------------------------------------- lamps, plates, mirrors
surf, surf_n = B.Surface(rear), B.Surface(nose)
y, rx, rz = B.fit_front_lamp(surf_n, 0.0, 0.72, 0.18, 0.12, 1)
u, l = P.headlamp("Headlamp_C", col, mats, w=0.18, h=0.12, d=0.07, projector=False)
for o in (u, l):
    o.location = (0, y if y is not None else 1.13, 0.72)
    o.rotation_euler.x = rx
parts += [u, l]
# Open the nose skin behind the lens, or it hides the reflectors.
l["recessed"] = True
bpy.ops.mesh.primitive_cube_add(size=1.0, location=u.location, rotation=u.rotation_euler)
cut = bpy.context.object
cut.scale = (0.172, 0.12, 0.112)
bpy.context.view_layer.objects.active = nose
mod = nose.modifiers.new("LampHole", "BOOLEAN")
mod.operation, mod.solver, mod.object = "DIFFERENCE", "EXACT", cut
bpy.ops.object.modifier_apply(modifier=mod.name)
bpy.data.objects.remove(cut, do_unlink=True)
for sx in (-1, 1):
    iy = surf_n.end_y(sx * 0.36, 0.80) or 0.9
    rbox("Indicator", (sx * 0.36, iy - 0.004, 0.80), (0.07, 0.03, 0.05), mats["lens_amber"], 0.01)
    ty = surf.end_y(sx * 0.50, 0.62, front=False) or -1.32
    u, l = P.taillamp("Taillamp_%s" % ("L" if sx < 0 else "R"), col, mats, w=0.12, h=0.20, d=0.05, side=sx)
    for o in (u, l):
        o.location = (sx * 0.50, ty - 0.006, 0.62)
    parts += [u, l]
    m = P.side_mirror("Mirror", col, mats, mats["trim"])
    m.location = (sx * 0.55, 0.57, 1.12)
    if sx < 0:
        m.data.transform(Matrix.Scale(-1, 4, (1, 0, 0)))
        m.data.flip_normals()
    parts.append(m)
pf = P.number_plate("PlateFront", col, mats, w=0.30, h=0.09, text="RIR 418")
pf.location = (0, (surf_n.end_y(0, 0.59) or 1.12) + 0.006, 0.59)
pr = P.number_plate("PlateRear", col, mats, w=0.34, h=0.10, text="RIR 418")
pr.location = (0, (surf.end_y(0, 0.56, front=False) or -1.33) - 0.006, 0.56)
pr.rotation_euler.z = math.pi
parts += [pf, pr]
rbox("EngineVent", (0, (surf.end_y(0, 0.80, front=False) or -1.33) - 0.002, 0.80), (0.56, 0.012, 0.12), mats["trim"], 0.004, 1)
rbox("BumperRear", (0, -1.36, 0.40), (1.10, 0.05, 0.06), mats["chrome"], 0.015)
ex = P.exhaust_tip("Exhaust", col, mats, 0.02, 0.12)
ex.location = (0.36, -1.32, 0.32)
ex.rotation_euler.z = -math.pi / 2
parts.append(ex)

# ------------------------------------------------------------- seats, handlebar, driver
rbox("DriverSeat", (0, 0.02, 0.66), (0.52, 0.30, 0.10), mats["interior"], 0.03)
rbox("DriverSeatBox", (0, 0.02, 0.50), (0.46, 0.26, 0.22), paint, 0.015)
rbox("Bench", (0, -0.84, 0.985), (1.10, 0.10, 0.02), mats["interior"], 0.006, 1)
rbox("BenchSeat", (0, -0.72, 0.68), (1.16, 0.46, 0.12), mats["interior"], 0.03)
rbox("BenchBack", (0, -0.98, 1.14), (1.14, 0.09, 0.44), mats["interior"], 0.03, 2, 8)
tube("SteeringColumn", (0, 0.66, 0.66), (0, 0.46, 1.03), 0.02, mats["trim"])
for sx in (-1, 1):
    tube("Handlebar", (0, 0.46, 1.03), (sx * 0.27, 0.40, 1.05), 0.012, mats["chrome"])
    tube("Grip", (sx * 0.20, 0.415, 1.045), (sx * 0.30, 0.393, 1.053), 0.018, mats["rubber"])
parts.append(vkit_rider.seated("SawariDriver", col, hip=(0, 0.0, 0.80), hands=(0.25, 0.40, 1.07),
                               feet=(0.16, 0.40, 0.41), lean=6, cloth=(0.50, 0.44, 0.33)))

# ------------------------------------------------------------- assemble, LODs, export, preview
for o in parts:
    o.parent = None
lods = B.make_lods(parts, root, col)
for w in wheels:
    w.parent = root
vkit_stage.studio(target=(0, 0.0, 0.85), distance=5.2, height=1.3, azimuth=38)
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(ROOT, "Blender", "Vehicles", NAME + ".blend"), copy=True)
vkit_stage.export_fbx(col, os.path.join(ROOT, "Assets", "Art", "Vehicles", NAME, NAME + ".fbx"))
for o in lods[1:]:
    o.hide_render = True
vkit_stage.render(os.path.join(ROOT, "Verification", "Vehicles", NAME + "_rear.png"))
cam = bpy.context.scene.camera
a = math.radians(180 + 35)
cam.location = Vector((5.2 * math.sin(a), -5.2 * math.cos(a), 1.9))
cam.rotation_euler = (Vector((0, 0, 0.85)) - cam.location).to_track_quat("-Z", "Y").to_euler()
vkit_stage.render(os.path.join(ROOT, "Verification", "Vehicles", NAME + "_front.png"))
sys.stdout.write("TRIS body %s wheel %d\n" % ([sum(len(p.vertices) - 2 for p in o.data.polygons) for o in lods],
                                              sum(len(p.vertices) - 2 for p in wheels[0].data.polygons)))
