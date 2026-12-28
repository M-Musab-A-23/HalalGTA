"""Kohsar Rawal 1.8: fictional sporty C-segment sedan (V4).

Longer, lower and wider than the Shaheen: 4.66 m long, 1.80 m wide, 1.415 m tall,
2.70 m wheelbase, fastback-style roofline, 215/50 R17 five-spoke alloys, right-hand drive.
Derived from car_shaheen16.py by derive_rawal18.py.
Run: blender -b --python Tools/vehicles/car_rawal18.py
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

NAME = "Rawal18"
vkit_stage.clear_scene()
mats = vkit_materials.library()
paint = vkit_materials.car_paint("Paint Rawal crimson", (0.40, 0.025, 0.045), metallic=0.65)
col = bpy.data.collections.new(NAME)
bpy.context.scene.collection.children.link(col)
root = bpy.data.objects.new(NAME, None)
col.objects.link(root)
parts = []

# ------------------------------------------------------------- lower body
lower = [dict(y=-2.33, hw=0.70, zb=0.42, zt=0.90), dict(y=-2.28, hw=0.83, zb=0.33, zt=0.98),
         dict(y=-2.10, hw=0.895, zb=0.28, zt=1.00), dict(y=-1.30, hw=0.90, zb=0.26, zt=0.99),
         dict(y=0.95, hw=0.90, zb=0.26, zt=0.95), dict(y=1.15, hw=0.90, zb=0.26, zt=0.91),
         dict(y=1.98, hw=0.88, zb=0.28, zt=0.82), dict(y=2.22, hw=0.81, zb=0.33, zt=0.74),
         dict(y=2.33, hw=0.62, zb=0.42, zt=0.66)]
body = B.loft("Body", col, lower, [paint, mats["underbody"]], n=80, exponent=4.5, taper=0.0, step=0.03)
B.assign(body, lambda c, n: 1 if n.z < -0.6 else None)

# ------------------------------------------------------------- cabin / greenhouse
BELT = 0.95
cabin_ctl = [dict(y=-1.86, hw=0.80, zb=0.98, zt=0.995), dict(y=-1.40, hw=0.82, zb=0.97, zt=1.26),
             dict(y=-0.80, hw=0.835, zb=0.965, zt=1.395), dict(y=0.0, hw=0.845, zb=0.95, zt=1.415),
             dict(y=0.30, hw=0.845, zb=0.945, zt=1.40), dict(y=1.12, hw=0.83, zb=0.925, zt=0.975),
             dict(y=1.19, hw=0.82, zb=0.925, zt=0.93)]
TAPER = 0.18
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
        return 1 if abs(c.x) < hw - 0.09 and 0.38 < c.y < 1.09 else None
    if n.y < -0.3 and n.z > 0.2:                                   # rear window
        return 1 if abs(c.x) < hw - 0.12 and -1.78 < c.y < -0.88 else None
    if c.z < zb + 0.035 or c.z > zt - 0.05:
        return None
    if abs(n.x) > 0.55:                                            # side glass
        front = -0.22 < c.y < 1.0                                 # top edge follows the A-pillar
        rear = -1.20 < c.y < -0.32                                 # top edge follows the C-pillar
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
tyre_w, aspect, rim_in = 215, 50, 17
ro = rim_in * 0.0254 / 2 + tyre_w / 1000 * aspect / 100
AXLE_F, AXLE_R, TRACK = 1.40, -1.30, 0.775
parts += B.cut_arches(body, [AXLE_F, AXLE_R], 0.90, 0.37, ro + 0.03, mats["underbody"], col, min_z=0.28)
wheels = []
for tag, y in (("F", AXLE_F), ("R", AXLE_R)):
    for side, sx in (("L", -1), ("R", 1)):
        w, cal, _ = P.wheel_assembly(f"Wheel_{tag}{side}", col, mats, tyre_w, aspect, rim_in, 7.0, "alloy5")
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

bf = B.loft("BumperFront", col, [dict(y=1.70, hw=0.895, zb=0.29, zt=0.60), dict(y=2.10, hw=0.86, zb=0.30, zt=0.62),
                                   dict(y=2.30, hw=0.74, zb=0.32, zt=0.62), dict(y=2.36, hw=0.56, zb=0.34, zt=0.60)],
            [paint], n=56, exponent=5.0, step=0.025)
br = B.loft("BumperRear", col, [dict(y=-2.37, hw=0.62, zb=0.34, zt=0.66), dict(y=-2.30, hw=0.80, zb=0.32, zt=0.68),
                                  dict(y=-2.10, hw=0.88, zb=0.30, zt=0.68), dict(y=-1.70, hw=0.895, zb=0.29, zt=0.66)],
            [paint], n=56, exponent=5.0, step=0.025)
parts += [bf, br]
rbox("LowerGrille", (0, 2.35, 0.44), (0.86, 0.04, 0.16), mats["trim_gloss"], 0.035, 3)
for k in range(3):
    rbox("LowerGrilleBar", (0, 2.372, 0.39 + k * 0.05), (0.8, 0.008, 0.01), mats["trim"], 0.003, 1)
rbox("RearDiffuser", (0, -2.355, 0.37), (1.1, 0.03, 0.07), mats["trim"], 0.015)
for sx in (-1, 1):
    rbox("FogLamp", (sx * 0.64, 2.31, 0.44), (0.14, 0.04, 0.06), mats["lens"], 0.02)
    rbox("FogBezel", (sx * 0.64, 2.30, 0.44), (0.2, 0.04, 0.1), mats["trim_gloss"], 0.03)
gy = surf.end_y(0, 0.68) or 2.30
rbox("Grille", (0, gy - 0.01, 0.68), (0.56, 0.04, 0.06), mats["trim_gloss"], 0.025)
rbox("GrilleChrome", (0, gy + 0.008, 0.71), (0.58, 0.01, 0.012), mats["chrome"], 0.005, 2)
rbox("Badge", (0, gy + 0.014, 0.68), (0.10, 0.008, 0.05), mats["chrome"], 0.02)
for sx in (-1, 1):
    # Slim lamps on the sloping leading edge of the bonnet (the nose is flat only below 0.65 m and
    # rolls back at ~50 deg above it), so they may tilt back further than on the other cars.
    x, lw, lh, lz = sx * 0.52, 0.42, 0.08, 0.705
    y, rx, rz = B.fit_front_lamp(surf, x, lz, lw, lh, sx, max_pitch=60.0)
    y = y if y is not None else 2.2
    u, l = P.headlamp(f"Headlamp_{'L' if sx < 0 else 'R'}", col, mats, w=lw, h=lh, d=0.12, projector=True, side=sx)
    for o in (u, l):
        o.location = (x, y, lz)
        o.rotation_euler.x = rx
        o.rotation_euler.z = rz
    parts += [u, l]
    x = sx * 0.6
    y, rx, rz = B.fit_rear_lamp(surf, x, 0.9, 0.38, 0.12, sx)      # flush: set deeper, the body hid the indicator
    y = y if y is not None else -2.25
    u, l = P.taillamp(f"Taillamp_{'L' if sx < 0 else 'R'}", col, mats, w=0.38, h=0.12, d=0.08, side=sx)
    for o in (u, l):
        o.location = (x, y, 0.9)
        o.rotation_euler.x = rx
        o.rotation_euler.z = rz
    parts += [u, l]
    rbox("RearReflector", (sx * 0.7, -2.35, 0.45), (0.14, 0.03, 0.03), mats["lens_red"], 0.008)
fy, ry = 2.36, -2.37
rbox("BootChrome", (0, (surf.end_y(0, 0.9, front=False) or -2.29) - 0.006, 0.9), (0.62, 0.012, 0.03), mats["chrome"], 0.008)

# number plates (Islamabad-style white plates; text added as texture later)
pf = P.number_plate("PlateFront", col, mats, text="ICT 1188")
pf.location = (0, 2.40, 0.54)
pr = P.number_plate("PlateRear", col, mats, text="ICT 1188")
pr.location = (0, (surf.end_y(0, 0.80, front=False) or -2.3) - 0.008, 0.80)
pr.rotation_euler.z = math.pi
parts += [pf, pr]

# ------------------------------------------------------------- side details
for sx in (-1, 1):
    m = P.side_mirror("Mirror", col, mats, paint)
    m.location = ((surf_cab.side_x(0.5, 0.97, sx) or sx * 0.84) - sx * 0.03, 0.88, 1.03)
    if sx < 0:
        mirror_x(m)
    parts.append(m)
    for y in (0.28, -0.72):
        h = P.door_handle("DoorHandle", col, mats, mats["chrome"])
        h.location = ((surf.side_x(y, 0.93, sx) or sx * 0.89), y, 0.93)
        if sx < 0:
            mirror_x(h)
        parts.append(h)
    rbox("SideSkirt", ((surf.side_x(0.03, 0.34, sx) or sx * 0.89) + sx * 0.004, 0.03, 0.33),
         (0.02, 1.9, 0.06), mats["trim"], 0.01, 2)
    rbox("WindowChrome", ((surf_cab.side_x(-0.05, BELT + 0.02, sx) or sx * 0.84) + sx * 0.004, -0.05, BELT + 0.02),
         (0.012, 2.0, 0.014), mats["chrome"], 0.004, 2)
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf,
                         [(1.02, z) for z in [0.68, 0.76, 0.86, 0.95]]))
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf,
                         [(-0.31, z) for z in [0.33, 0.50, 0.66, 0.82, 0.98]]))
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf,
                         [(-1.12, z) for z in [0.99, 0.90, 0.80, 0.72]]))
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf,
                         [(y / 20, 0.34) for y in range(20, -18, -2)]))
fuel = bmesh.new()
P.add_cylinder(fuel, Vector((0, 0, 0)), 0.055, 0.006, 32)
fc = P.new_object("FuelCap", fuel, col, [paint])
fc.location = ((surf.side_x(-1.75, 0.9, 1) or 0.89) + 0.002, -1.75, 0.9)
parts.append(fc)
for x in (-0.36, 0.06):
    wp = P.wiper("Wiper", col, mats, 0.42)
    wp.location = (x * 1.25, 1.07, 0.975)
    wp.rotation_euler = (math.radians(-28), 0, 0)
    parts.append(wp)
ex = P.exhaust_tip("Exhaust", col, mats, 0.024, 0.1)
ex.location = (-0.5, -2.34, 0.3)
parts.append(ex)

parts += B.bonnet_lines(col, mats["rubber_seal"], surf, 1.15, 2.22, 0.76)
parts += B.bonnet_lines(col, mats["rubber_seal"], surf, -1.74, -2.24, 0.72)

# ------------------------------------------------------------- interior (right-hand drive)
for sx in (-1, 1):
    rbox("SeatCushion", (sx * 0.38, 0.05, 0.5), (0.46, 0.48, 0.12), mats["interior"], 0.04)
    seat_back = rbox("SeatBack", (sx * 0.38, -0.22, 0.82), (0.44, 0.1, 0.58), mats["interior"], 0.04)
    seat_back.rotation_euler.x = math.radians(-12)
    rbox("Headrest", (sx * 0.38, -0.27, 1.17), (0.24, 0.08, 0.14), mats["interior"], 0.03)
rbox("RearBench", (0, -0.85, 0.5), (1.4, 0.48, 0.12), mats["interior"], 0.04)
rb = rbox("RearBenchBack", (0, -1.12, 0.8), (1.4, 0.1, 0.54), mats["interior"], 0.04)
rb.rotation_euler.x = math.radians(-14)
rbox("Dashboard", (0, 0.82, 0.86), (1.56, 0.34, 0.18), mats["interior_plastic"], 0.04)
rbox("InstrumentHood", (0.4, 0.72, 0.97), (0.34, 0.14, 0.07), mats["interior_plastic"], 0.03)
sw = bmesh.new()
bmesh.ops.create_circle(sw, segments=32, radius=0.18)
torus = bpy.data.meshes.new("Steering")
bpy.ops.mesh.primitive_torus_add(major_radius=0.18, minor_radius=0.016, major_segments=40, minor_segments=10,
                                 location=(0.4, 0.56, 0.93), rotation=(math.radians(62), 0, 0))
steer = bpy.context.object
steer.name = "SteeringWheel"
steer.data.materials.append(mats["interior_plastic"])
for o in list(steer.users_collection):
    o.objects.unlink(steer)
col.objects.link(steer)
parts.append(steer)
sw.free()
rbox("Floor", (0, -0.2, 0.34), (1.64, 2.9, 0.02), mats["interior"], 0.0, 1)

# ------------------------------------------------------------- assemble, LODs, export, preview
for o in parts:
    o.parent = None
lods = B.make_lods(parts, root, col)
for w in wheels:
    w.parent = root
vkit_stage.studio(target=(0, 0.15, 0.6), distance=7.6, height=1.6, azimuth=38)
blend = os.path.join(ROOT, "Blender", "Vehicles", NAME + ".blend")
bpy.ops.wm.save_as_mainfile(filepath=blend, copy=True)
vkit_stage.export_fbx(col, os.path.join(ROOT, "Assets", "Art", "Vehicles", NAME, NAME + ".fbx"))
for o in lods[1:]:
    o.hide_render = True
vkit_stage.render(os.path.join(ROOT, "Verification", "Vehicles", NAME + "_rear.png"))
cam = bpy.context.scene.camera
a = math.radians(180 + 30)
cam.location = Vector((7.6 * math.sin(a), -7.6 * math.cos(a), 2.2))
cam.rotation_euler = (Vector((0, -0.2, 0.6)) - cam.location).to_track_quat("-Z", "Y").to_euler()
vkit_stage.render(os.path.join(ROOT, "Verification", "Vehicles", NAME + "_front.png"))
result = {"lod_tris": [sum(len(p.vertices) - 2 for p in o.data.polygons) for o in lods],
          "wheel_tris": sum(len(p.vertices) - 2 for p in wheels[0].data.polygons)}
