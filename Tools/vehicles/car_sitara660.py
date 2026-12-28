"""Kohsar Sitara 660: fictional modern 5-door 660 cc city hatchback.

Proportions of today's tall kei-class city cars: 3.395 m long, 1.49 m wide,
1.475 m tall, 2.36 m wheelbase, 145/70 R13 wheels with covers, right-hand drive.
Run inside Blender: exec(open(r"D:/HalalGTA/Tools/vehicles/car_sitara660.py").read())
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

NAME = "Sitara660"
vkit_stage.clear_scene()
mats = vkit_materials.library()
paint = vkit_materials.car_paint("Paint Sitara cerise red", (0.42, 0.015, 0.03), metallic=0.5)
col = bpy.data.collections.new(NAME)
bpy.context.scene.collection.children.link(col)
root = bpy.data.objects.new(NAME, None)
col.objects.link(root)
parts = []

# ------------------------------------------------------------- lower body
lower = [dict(y=-1.70, hw=0.66, zb=0.38, zt=0.95), dict(y=-1.66, hw=0.72, zb=0.29, zt=1.0),
         dict(y=-1.55, hw=0.745, zb=0.25, zt=1.01), dict(y=0.55, hw=0.745, zb=0.24, zt=0.975),
         dict(y=0.78, hw=0.745, zb=0.24, zt=0.92), dict(y=1.42, hw=0.74, zb=0.25, zt=0.845),
         dict(y=1.62, hw=0.70, zb=0.31, zt=0.79), dict(y=1.70, hw=0.60, zb=0.41, zt=0.72)]
body = B.loft("Body", col, lower, [paint, mats["underbody"]], n=72, exponent=4.5, taper=0.0)
B.assign(body, lambda c, n: 1 if n.z < -0.6 else None)

# ------------------------------------------------------------- cabin / greenhouse
BELT = 0.96
cabin_ctl = [dict(y=-1.675, hw=0.69, zb=BELT, zt=0.985), dict(y=-1.65, hw=0.70, zb=BELT, zt=1.12),
             dict(y=-1.56, hw=0.70, zb=BELT, zt=1.43), dict(y=-1.42, hw=0.70, zb=BELT, zt=1.47),
             dict(y=0.0, hw=0.70, zb=BELT, zt=1.48), dict(y=0.18, hw=0.70, zb=BELT, zt=1.46),
             dict(y=0.80, hw=0.685, zb=0.91, zt=0.99), dict(y=0.86, hw=0.68, zb=0.91, zt=0.925)]
TAPER = 0.13
cabin = B.loft("Cabin", col, cabin_ctl, [paint, mats["glass_tint"], mats["rubber_seal"]],
               n=120, exponent=4.0, taper=TAPER, step=0.012)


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
    if n.y > 0.3 and n.z > 0.2:                                    # windscreen
        return 1 if abs(c.x) < hw - 0.08 and 0.25 < c.y < 0.77 else None
    if n.y < -0.5 and c.y < -1.5:                                  # hatch glass
        return 1 if abs(c.x) < hw - 0.11 and 1.03 < c.z < 1.40 else None
    if c.z < BELT + 0.035 or c.z > zt - 0.045:
        return None
    if abs(n.x) > 0.55:                                            # side glass
        front = -0.30 < c.y < 0.62                                 # top edge follows the A-pillar
        rear = -1.18 < c.y < -0.40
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
tyre_w, aspect, rim_in = 145, 70, 13
ro = rim_in * 0.0254 / 2 + tyre_w / 1000 * aspect / 100
AXLE_F, AXLE_R, TRACK = 1.08, -1.28, 0.655
parts += B.cut_arches(body, [AXLE_F, AXLE_R], 0.745, 0.315, ro + 0.03, mats["underbody"], col, min_z=0.25)
wheels = []
for tag, y in (("F", AXLE_F), ("R", AXLE_R)):
    for side, sx in (("L", -1), ("R", 1)):
        w, cal, _ = P.wheel_assembly(f"Wheel_{tag}{side}", col, mats, tyre_w, aspect, rim_in, 4.5, "steel")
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
bf = B.loft("BumperFront", col, [dict(y=1.43, hw=0.757, zb=0.27, zt=0.53), dict(y=1.62, hw=0.725, zb=0.27, zt=0.54),
                                   dict(y=1.70, hw=0.64, zb=0.28, zt=0.54), dict(y=1.745, hw=0.5, zb=0.30, zt=0.52)],
            [paint], n=48, exponent=5.0, step=0.02)
parts.append(bf)
fy = 1.70
rbox("LowerIntake", (0, 1.735, 0.37), (0.7, 0.03, 0.1), mats["trim"], 0.02)
br = B.loft("BumperRear", col, [dict(y=-1.745, hw=0.52, zb=0.30, zt=0.54), dict(y=-1.70, hw=0.66, zb=0.28, zt=0.56),
                                  dict(y=-1.64, hw=0.735, zb=0.27, zt=0.56), dict(y=-1.57, hw=0.757, zb=0.27, zt=0.555)],
            [paint], n=48, exponent=5.0, step=0.02)
parts.append(br)
ry = -1.70
rbox("RearDiffuser", (0, -1.735, 0.32), (0.9, 0.03, 0.06), mats["trim"], 0.015)
for sx in (-1, 1):
    rbox("FogLamp", (sx * 0.5, 1.718, 0.37), (0.11, 0.03, 0.055), mats["lens"], 0.02)
gy = surf.end_y(0, 0.62) or 1.66
rbox("Grille", (0, gy + 0.004, 0.62), (0.5, 0.02, 0.08), mats["trim_gloss"], 0.025)
rbox("GrilleBar", (0, gy + 0.016, 0.62), (0.48, 0.008, 0.012), mats["chrome"], 0.004, 1)
rbox("Badge", (0, gy + 0.024, 0.62), (0.085, 0.006, 0.05), mats["chrome"], 0.014)
for sx in (-1, 1):
    x = sx * 0.45
    y, rx, rz = B.fit_front_lamp(surf, x, 0.655, 0.34, 0.13, sx)
    y = y if y is not None else 1.65
    u, l = P.headlamp(f"Headlamp_{'L' if sx < 0 else 'R'}", col, mats, w=0.34, h=0.13, d=0.12, projector=True, side=sx)
    for o in (u, l):
        o.location = (x, y, 0.655)
        o.rotation_euler.x = rx
        o.rotation_euler.z = rz
    parts += [u, l]
    x = sx * 0.63
    y, rx, rz = B.fit_rear_lamp(surf, x, 0.76, 0.15, 0.34, sx)      # flush: set deeper, the body hid the indicator
    y = y if y is not None else -1.64
    u, l = P.taillamp(f"Taillamp_{'L' if sx < 0 else 'R'}", col, mats, w=0.15, h=0.34, d=0.1, side=sx)
    for o in (u, l):
        o.location = (x, y, 0.76)
        o.rotation_euler.x = rx
        o.rotation_euler.z = rz
    parts += [u, l]
    rbox("RearReflector", (sx * 0.56, -1.718, 0.38), (0.1, 0.03, 0.03), mats["lens_red"], 0.008)

# number plates (Islamabad-style white plates; text added as texture later)
pf = P.number_plate("PlateFront", col, mats, text="ICT 5560")
pf.location = (0, 1.748, 0.45)
pr = P.number_plate("PlateRear", col, mats, text="ICT 5560")
pr.location = (0, (surf.end_y(0, 0.70, front=False) or -1.66) - 0.008, 0.70)
pr.rotation_euler.z = math.pi
parts += [pf, pr]

# ------------------------------------------------------------- side details
for sx in (-1, 1):
    m = P.side_mirror("Mirror", col, mats, paint)
    m.location = ((surf_cab.side_x(0.5, 0.97, sx) or sx * 0.70) - sx * 0.1, 0.64, 0.985)
    if sx < 0:
        mirror_x(m)
    parts.append(m)
    for y in (0.02, -0.82):
        h = P.door_handle("DoorHandle", col, mats, paint)
        h.location = ((surf.side_x(y, 0.9, sx) or sx * 0.74), y, 0.9)
        if sx < 0:
            mirror_x(h)
        parts.append(h)
    rbox("SideSkirt", ((surf.side_x(-0.1, 0.32, sx) or sx * 0.74) + sx * 0.004, -0.1, 0.3),
         (0.02, 1.68, 0.06), mats["trim"], 0.01, 2)
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf,
                         [(0.74, z) for z in [0.33, 0.48, 0.63, 0.78, 0.93]]))
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf,
                         [(-0.34, z) for z in [0.30, 0.48, 0.63, 0.78, 0.96]]))
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf,
                         [(-1.13, z) for z in [0.96, 0.85, 0.74, 0.66, 0.62]]))
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf,
                         [(y / 20, 0.30) for y in range(14, -22, -2)]))
fuel = bmesh.new()
P.add_cylinder(fuel, Vector((0, 0, 0)), 0.055, 0.006, 32)
fc = P.new_object("FuelCap", fuel, col, [paint])
fc.location = ((surf.side_x(-1.45, 0.86, 1) or 0.74) + 0.002, -1.45, 0.86)
parts.append(fc)
for x in (-0.36, 0.06):
    wp = P.wiper("Wiper", col, mats, 0.42)
    wp.location = (x, 0.82, 0.965)
    wp.rotation_euler = (math.radians(-28), 0, 0)
    parts.append(wp)
ex = P.exhaust_tip("Exhaust", col, mats, 0.024, 0.1)
ex.location = (-0.45, -1.72, 0.25)
parts.append(ex)

parts += B.bonnet_lines(col, mats["rubber_seal"], surf, 0.88, 1.64, 0.62)

# ------------------------------------------------------------- interior (right-hand drive)
for sx in (-1, 1):
    rbox("SeatCushion", (sx * 0.31, -0.12, 0.52), (0.46, 0.48, 0.12), mats["interior"], 0.04)
    seat_back = rbox("SeatBack", (sx * 0.31, -0.38, 0.84), (0.44, 0.1, 0.58), mats["interior"], 0.04)
    seat_back.rotation_euler.x = math.radians(-12)
    rbox("Headrest", (sx * 0.31, -0.43, 1.2), (0.24, 0.08, 0.14), mats["interior"], 0.03)
rbox("RearBench", (0, -1.0, 0.52), (1.24, 0.44, 0.12), mats["interior"], 0.04)
rb = rbox("RearBenchBack", (0, -1.24, 0.82), (1.24, 0.1, 0.54), mats["interior"], 0.04)
rb.rotation_euler.x = math.radians(-14)
rbox("Dashboard", (0, 0.6, 0.86), (1.3, 0.3, 0.17), mats["interior_plastic"], 0.04)
rbox("InstrumentHood", (0.33, 0.52, 0.96), (0.34, 0.14, 0.07), mats["interior_plastic"], 0.03)
sw = bmesh.new()
bmesh.ops.create_circle(sw, segments=32, radius=0.18)
torus = bpy.data.meshes.new("Steering")
bpy.ops.mesh.primitive_torus_add(major_radius=0.18, minor_radius=0.016, major_segments=40, minor_segments=10,
                                 location=(0.33, 0.38, 0.94), rotation=(math.radians(62), 0, 0))
steer = bpy.context.object
steer.name = "SteeringWheel"
steer.data.materials.append(mats["interior_plastic"])
for o in list(steer.users_collection):
    o.objects.unlink(steer)
col.objects.link(steer)
parts.append(steer)
sw.free()
rbox("Floor", (0, -0.3, 0.33), (1.38, 2.7, 0.02), mats["interior"], 0.0, 1)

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
