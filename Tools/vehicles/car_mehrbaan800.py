"""Kohsar Mehrbaan 800: fictional 5-door 800 cc city hatchback.

Real-world proportions of the classic Pakistani small car: 3.30 m long, 1.40 m wide,
1.40 m tall, 2.175 m wheelbase, 145/70 R12 steel wheels, right-hand drive.
Run inside Blender: exec(open(r"D:/HalalGTA/Tools/vehicles/car_mehrbaan800.py").read())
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
import vkit_materials, vkit_parts, vkit_stage, vkit_body
for m in (vkit_materials, vkit_parts, vkit_stage, vkit_body):
    importlib.reload(m)
P, B = vkit_parts, vkit_body

NAME = "Mehrbaan800"
vkit_stage.clear_scene()
mats = vkit_materials.library()
paint = vkit_materials.car_paint("Paint Mehrbaan white", (0.86, 0.86, 0.84), metallic=0.05)
bumper = vkit_materials.simple("Bumper grey", (0.11, 0.115, 0.12), 0.0, 0.55)
col = bpy.data.collections.new(NAME)
bpy.context.scene.collection.children.link(col)
root = bpy.data.objects.new(NAME, None)
col.objects.link(root)
parts = []

# ------------------------------------------------------------- lower body
lower = [dict(y=-1.66, hw=0.62, zb=0.33, zt=0.86), dict(y=-1.62, hw=0.68, zb=0.27, zt=0.92),
         dict(y=-1.52, hw=0.70, zb=0.23, zt=0.935), dict(y=0.70, hw=0.70, zb=0.22, zt=0.935),
         dict(y=0.80, hw=0.70, zb=0.22, zt=0.875), dict(y=1.45, hw=0.70, zb=0.23, zt=0.825),
         dict(y=1.60, hw=0.68, zb=0.27, zt=0.785), dict(y=1.66, hw=0.62, zb=0.34, zt=0.73)]
body = B.loft("Body", col, lower, [paint, mats["underbody"]], n=64, exponent=7.0, taper=0.0)
B.assign(body, lambda c, n: 1 if n.z < -0.6 else None)

# ------------------------------------------------------------- cabin / greenhouse
BELT = 0.89
cabin_ctl = [dict(y=-1.585, hw=0.655, zb=BELT, zt=0.905), dict(y=-1.53, hw=0.66, zb=BELT, zt=1.03),
             dict(y=-1.22, hw=0.66, zb=BELT, zt=1.365), dict(y=-1.10, hw=0.66, zb=BELT, zt=1.40),
             dict(y=0.05, hw=0.66, zb=BELT, zt=1.39), dict(y=0.15, hw=0.66, zb=BELT, zt=1.37),
             dict(y=0.72, hw=0.645, zb=0.86, zt=0.94), dict(y=0.79, hw=0.64, zb=0.86, zt=0.87)]
TAPER = 0.15
cabin = B.loft("Cabin", col, cabin_ctl, [paint, mats["glass_tint"], mats["rubber_seal"]],
               n=120, exponent=5.0, taper=TAPER, step=0.012)


def interp(y, key):
    cs = sorted(cabin_ctl, key=lambda c: c["y"])
    if y <= cs[0]["y"]:
        return cs[0][key]
    for a, b in zip(cs, cs[1:]):
        if a["y"] <= y <= b["y"]:
            t = (y - a["y"]) / (b["y"] - a["y"])
            return a[key] + (b[key] - a[key]) * t
    return cs[-1][key]


def glass_rule(c, n):
    zb, zt = interp(c.y, "zb"), interp(c.y, "zt")
    h = min(1.0, (c.z - zb) / max(1e-4, zt - zb))
    hw = interp(c.y, "hw") * (1 - TAPER * h)
    if n.y > 0.3 and n.z > 0.25:                                   # windscreen
        return 1 if abs(c.x) < hw - 0.08 and 0.21 < c.y < 0.69 else None
    if n.y < -0.3 and n.z > 0.15:                                  # hatch glass
        return 1 if abs(c.x) < hw - 0.10 and -1.49 < c.y < -1.25 else None
    if c.z < BELT + 0.035 or c.z > zt - 0.045:
        return None
    if abs(n.x) > 0.55:                                            # side glass
        front = -0.34 < c.y < 0.56                                 # top edge follows the A-pillar
        rear = -1.03 < c.y < -0.44
        return 1 if (front or rear) else None
    return None


B.assign(cabin, glass_rule)
# rubber seal ring around every glazed opening
bm = bmesh.new()
bm.from_mesh(cabin.data)
glass_faces = {f.index for f in bm.faces if f.material_index == 1}
for f in bm.faces:
    if f.material_index == 0 and any(g.index in glass_faces for e in f.edges for g in e.link_faces):
        f.material_index = 2
bm.to_mesh(cabin.data)
bm.free()
parts += [body, cabin]

# ------------------------------------------------------------- wheels and arches
tyre_w, aspect, rim_in = 145, 70, 12
ro = rim_in * 0.0254 / 2 + tyre_w / 1000 * aspect / 100
AXLE_F, AXLE_R, TRACK = 1.03, -1.145, 0.605
parts += B.cut_arches(body, [AXLE_F, AXLE_R], 0.70, 0.30, ro + 0.025, mats["underbody"], col)
wheels = []
for tag, y in (("F", AXLE_F), ("R", AXLE_R)):
    for side, sx in (("L", -1), ("R", 1)):
        w, cal, _ = P.wheel_assembly(f"Wheel_{tag}{side}", col, mats, tyre_w, aspect, rim_in, 4.0, "steel")
        for o in (w, cal):
            o.location = (sx * TRACK, y, ro)
            o.rotation_euler.z = 0 if sx > 0 else math.pi
            o.parent = root
        wheels.append(w)
        parts.append(cal)

def mirror_x(obj):
    """Mirror a part to the left side, keeping outward-facing normals."""
    obj.data = obj.data.copy()
    obj.data.transform(Matrix.Scale(-1, 4, (1, 0, 0)))
    obj.data.flip_normals()
    obj.location.x = -abs(obj.location.x) if obj.location.x else obj.location.x


surf = B.Surface(body)
surf_cab = B.Surface(cabin)

# ------------------------------------------------------------- bumpers, grille, lamps
def rbox(name, center, size, mat, bev=0.02, seg=3):
    bm = bmesh.new()
    P.add_box(bm, Vector(center), size)
    o = P.new_object(name, bm, col, [mat])
    P.bevel(o, bev, seg)
    parts.append(o)
    return o

fy = surf.end_y(0, 0.36) or 1.66
ry = surf.end_y(0, 0.36, front=False) or -1.66
rbox("BumperFront", (0, fy + 0.035, 0.34), (1.44, 0.11, 0.17), bumper, 0.035)
rbox("BumperRear", (0, ry - 0.035, 0.34), (1.44, 0.11, 0.17), bumper, 0.035)
for sx in (-1, 1):
    rbox("BumperFrontWrap", (sx * 0.69, fy - 0.12, 0.34), (0.08, 0.26, 0.15), bumper, 0.03)
    rbox("BumperRearWrap", (sx * 0.69, ry + 0.12, 0.34), (0.08, 0.26, 0.15), bumper, 0.03)
    rbox("Indicator", (sx * 0.56, fy + 0.09, 0.37), (0.12, 0.012, 0.05), mats["lens_amber"], 0.008)
gy = surf.end_y(0, 0.64) or 1.64
rbox("Grille", (0, gy + 0.004, 0.635), (0.56, 0.02, 0.13), mats["trim"], 0.01)
for k in range(4):
    rbox("GrilleSlat", (0, gy + 0.016, 0.59 + k * 0.03), (0.52, 0.008, 0.008), mats["chrome"], 0.002, 1)
rbox("Badge", (0, gy + 0.022, 0.64), (0.07, 0.006, 0.035), mats["chrome"], 0.012)
for sx in (-1, 1):
    x = sx * 0.465
    y = (surf.end_y(x, 0.64) or 1.63)
    u, l = P.headlamp(f"Headlamp_{'L' if sx < 0 else 'R'}", col, mats, w=0.30, h=0.15, d=0.12, projector=False, side=sx)
    for o in (u, l):
        o.location = (x, y + 0.003, 0.64)
    parts += [u, l]
    x = sx * 0.6
    y = (surf.end_y(x, 0.72, front=False) or -1.62)
    u, l = P.taillamp(f"Taillamp_{'L' if sx < 0 else 'R'}", col, mats, w=0.13, h=0.30, d=0.1, side=sx)
    for o in (u, l):
        o.location = (x, y - 0.003, 0.72)
    parts += [u, l]
    rbox("RearReflector", (sx * 0.5, ry - 0.093, 0.36), (0.12, 0.01, 0.03), mats["lens_red"], 0.006)

# number plates (Islamabad-style white plates; text added as texture later)
pf = P.number_plate("PlateFront", col, mats, text="ICT 1987")
pf.location = (0, fy + 0.095, 0.33)
pr = P.number_plate("PlateRear", col, mats, text="ICT 1987")
pr.location = (0, (surf.end_y(0, 0.56, front=False) or -1.63) - 0.008, 0.56)
pr.rotation_euler.z = math.pi
parts += [pf, pr]

# ------------------------------------------------------------- side details
for sx in (-1, 1):
    m = P.side_mirror("Mirror", col, mats, mats["trim"])
    m.location = ((surf_cab.side_x(0.5, 0.97, sx) or sx * 0.66) - sx * 0.07, 0.5, 0.935)
    if sx < 0:
        mirror_x(m)
    parts.append(m)
    for y in (0.08, -0.62):
        h = P.door_handle("DoorHandle", col, mats, paint)
        h.location = ((surf.side_x(y, 0.84, sx) or sx * 0.7), y, 0.84)
        if sx < 0:
            mirror_x(h)
        parts.append(h)
    rbox("SideMoulding", ((surf.side_x(-0.2, 0.5, sx) or sx * 0.7) + sx * 0.006, -0.2, 0.5),
         (0.014, 1.55, 0.035), mats["trim"], 0.006, 2)
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf,
                         [(0.71, z) for z in [0.30, 0.45, 0.60, 0.75, 0.90]]))
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf,
                         [(-0.36, z) for z in [0.27, 0.45, 0.60, 0.75, 0.90]]))
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf,
                         [(-0.98, z) for z in [0.90, 0.80, 0.70, 0.62, 0.575]]))
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf,
                         [(y / 20, 0.265) for y in range(14, -18, -2)]))
fuel = bmesh.new()
P.add_cylinder(fuel, Vector((0, 0, 0)), 0.055, 0.006, 32)
fc = P.new_object("FuelCap", fuel, col, [paint])
fc.location = ((surf.side_x(-1.32, 0.78, 1) or 0.7) + 0.002, -1.32, 0.78)
parts.append(fc)
for x in (-0.36, 0.06):
    wp = P.wiper("Wiper", col, mats, 0.42)
    wp.location = (x, 0.76, 0.905)
    wp.rotation_euler = (math.radians(-28), 0, 0)
    parts.append(wp)
ex = P.exhaust_tip("Exhaust", col, mats, 0.022, 0.1)
ex.location = (-0.42, ry - 0.02, 0.2)
parts.append(ex)

parts += B.bonnet_lines(col, mats["rubber_seal"], surf, 0.82, 1.6, 0.6)

# ------------------------------------------------------------- interior (right-hand drive)
for sx in (-1, 1):
    rbox("SeatCushion", (sx * 0.3, -0.12, 0.47), (0.46, 0.48, 0.12), mats["interior"], 0.04)
    seat_back = rbox("SeatBack", (sx * 0.3, -0.38, 0.78), (0.44, 0.1, 0.58), mats["interior"], 0.04)
    seat_back.rotation_euler.x = math.radians(-12)
    rbox("Headrest", (sx * 0.3, -0.43, 1.13), (0.24, 0.08, 0.14), mats["interior"], 0.03)
rbox("RearBench", (0, -0.95, 0.47), (1.18, 0.42, 0.12), mats["interior"], 0.04)
rb = rbox("RearBenchBack", (0, -1.17, 0.76), (1.18, 0.1, 0.52), mats["interior"], 0.04)
rb.rotation_euler.x = math.radians(-14)
rbox("Dashboard", (0, 0.55, 0.8), (1.24, 0.28, 0.17), mats["interior_plastic"], 0.04)
rbox("InstrumentHood", (0.32, 0.47, 0.9), (0.34, 0.14, 0.07), mats["interior_plastic"], 0.03)
sw = bmesh.new()
bmesh.ops.create_circle(sw, segments=32, radius=0.18)
torus = bpy.data.meshes.new("Steering")
bpy.ops.mesh.primitive_torus_add(major_radius=0.18, minor_radius=0.016, major_segments=40, minor_segments=10,
                                 location=(0.32, 0.33, 0.88), rotation=(math.radians(62), 0, 0))
steer = bpy.context.object
steer.name = "SteeringWheel"
steer.data.materials.append(mats["interior_plastic"])
for o in list(steer.users_collection):
    o.objects.unlink(steer)
col.objects.link(steer)
parts.append(steer)
sw.free()
rbox("Floor", (0, -0.3, 0.3), (1.3, 2.5, 0.02), mats["interior"], 0.0, 1)

# ------------------------------------------------------------- assemble, LODs, export, preview
for o in parts:
    o.parent = None
lods = B.make_lods(parts, root, col)
for w in wheels:
    w.parent = root
vkit_stage.studio(target=(0, 0.15, 0.6), distance=6.2, height=1.5, azimuth=38)
blend = os.path.join(ROOT, "Blender", "Vehicles", NAME + ".blend")
bpy.ops.wm.save_as_mainfile(filepath=blend, copy=True)
vkit_stage.export_fbx(col, os.path.join(ROOT, "Assets", "Art", "Vehicles", NAME, NAME + ".fbx"))
for o in lods[1:]:
    o.hide_render = True
vkit_stage.render(os.path.join(ROOT, "Verification", "Vehicles", NAME + "_rear.png"))
cam = bpy.context.scene.camera
a = math.radians(180 + 30)
cam.location = Vector((6.2 * math.sin(a), -6.2 * math.cos(a), 2.1))
cam.rotation_euler = (Vector((0, -0.2, 0.6)) - cam.location).to_track_quat("-Z", "Y").to_euler()
vkit_stage.render(os.path.join(ROOT, "Verification", "Vehicles", NAME + "_front.png"))
result = {"lod_tris": [sum(len(p.vertices) - 2 for p in o.data.polygons) for o in lods],
          "wheel_tris": sum(len(p.vertices) - 2 for p in wheels[0].data.polygons)}
