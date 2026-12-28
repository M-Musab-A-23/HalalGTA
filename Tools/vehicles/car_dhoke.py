"""Mehran Motors Dhoke: fictional 800 cc cab-over carry van.

Proportions of the small carry vans used everywhere in Pakistan as family wagons
and route vans: 3.30 m long, 1.40 m wide, 1.88 m tall, 1.84 m wheelbase,
145/80 R12 steel wheels, sliding side doors, front seats over the front axle.
Run inside Blender: exec(open(r"D:/HalalGTA/Tools/vehicles/car_dhoke.py").read())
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

NAME = "Dhoke"
vkit_stage.clear_scene()
mats = vkit_materials.library()
paint = vkit_materials.car_paint("Paint Dhoke silk silver", (0.42, 0.44, 0.45), metallic=0.7)
col = bpy.data.collections.new(NAME)
bpy.context.scene.collection.children.link(col)
root = bpy.data.objects.new(NAME, None)
col.objects.link(root)
parts = []


# ------------------------------------------------------------- lower body
lower = [dict(y=-1.65, hw=0.64, zb=0.36, zt=0.92), dict(y=-1.62, hw=0.69, zb=0.30, zt=0.94),
         dict(y=-1.50, hw=0.70, zb=0.28, zt=0.95), dict(y=1.45, hw=0.70, zb=0.28, zt=0.95),
         dict(y=1.60, hw=0.69, zb=0.30, zt=0.93), dict(y=1.65, hw=0.64, zb=0.36, zt=0.90)]
body = B.loft("Body", col, lower, [paint, mats["underbody"]], n=80, exponent=4.5, taper=0.0, step=0.03)
B.assign(body, lambda c, n: 1 if n.z < -0.6 else None)

# ------------------------------------------------------------- cabin / greenhouse
BELT = 0.95
cabin_ctl = [dict(y=-1.64, hw=0.67, zb=0.92, zt=0.95), dict(y=-1.62, hw=0.68, zb=0.92, zt=1.84),
             dict(y=-1.40, hw=0.69, zb=0.93, zt=1.88), dict(y=1.30, hw=0.69, zb=0.93, zt=1.88),
             dict(y=1.45, hw=0.69, zb=0.93, zt=1.80), dict(y=1.62, hw=0.68, zb=0.92, zt=1.0),
             dict(y=1.65, hw=0.67, zb=0.92, zt=0.95)]
TAPER = 0.08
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
    if n.y > 0.5 and c.y > 1.3:                                    # windscreen
        return 1 if abs(c.x) < hw - 0.07 and 1.08 < c.z < 1.74 else None
    if n.y < -0.5 and c.y < -1.5:                                  # rear hatch glass
        return 1 if abs(c.x) < hw - 0.1 and 1.18 < c.z < 1.7 else None
    if c.z < zb + 0.04 or c.z > zt - 0.05:
        return None
    if abs(n.x) > 0.55:                                            # side glass
        front = 0.78 < c.y < 1.42
        rear = -0.52 < c.y < 0.62
        quarter = -1.48 < c.y < -0.66
        return 1 if (front or rear or quarter) and c.z > 1.14 else None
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
tyre_w, aspect, rim_in = 145, 80, 12
ro = rim_in * 0.0254 / 2 + tyre_w / 1000 * aspect / 100
AXLE_F, AXLE_R, TRACK = 1.08, -0.76, 0.6
parts += B.cut_arches(body, [AXLE_F, AXLE_R], 0.70, 0.30, ro + 0.025, mats["underbody"], col, min_z=0.28)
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


def mirror_x(obj):
    """Mirror a part to the left side, keeping outward-facing normals."""
    obj.data = obj.data.copy()
    obj.data.transform(Matrix.Scale(-1, 4, (1, 0, 0)))
    obj.data.flip_normals()
    obj.location.x = -abs(obj.location.x) if obj.location.x else obj.location.x


surf = B.Surface(body)
surf_cab = B.Surface(cabin)

surf = B.Surface(body)
surf_cab = B.Surface(cabin)

def rbox(name, center, size, mat, bev=0.02, seg=3):
    bm = bmesh.new()
    P.add_box(bm, Vector(center), size)
    o = P.new_object(name, bm, col, [mat])
    P.bevel(o, bev, seg)
    parts.append(o)
    return o


# ------------------------------------------------------------- gutters, slider rail, roof
for sx in (-1, 1):
    # Gutter follows the cab side (it narrows towards the front), sunk 6 mm so it never floats.
    ys = [-1.55 + i * (2.9 / 28) for i in range(29)]
    g = B.rail_along_side("RainGutter", col, mats["trim"], surf_cab, ys, 1.74, sx, size=0.016, sink=0.006)
    if g is not None:
        parts.append(g)
    rx = (surf.side_x(-0.6, 0.62, sx) or sx * 0.7)
    rbox("SliderRail", (rx + sx * 0.008, -0.62, 0.62), (0.016, 0.36, 0.025), mats["trim"], 0.006)
    rbox("RubStrip", (rx + sx * 0.012, 0.15, 0.55), (0.02, 1.4, 0.04), mats["trim"], 0.01)

# ------------------------------------------------------------- bumpers, grille, lamps
bf = B.loft("BumperFront", col, [dict(y=1.56, hw=0.70, zb=0.30, zt=0.48), dict(y=1.68, hw=0.68, zb=0.31, zt=0.49),
                                   dict(y=1.72, hw=0.55, zb=0.33, zt=0.47)],
            [mats["trim"]], n=48, exponent=5.0, step=0.025)
br = B.loft("BumperRear", col, [dict(y=-1.72, hw=0.55, zb=0.33, zt=0.47), dict(y=-1.68, hw=0.68, zb=0.31, zt=0.49),
                                  dict(y=-1.56, hw=0.70, zb=0.30, zt=0.48)],
            [mats["trim"]], n=48, exponent=5.0, step=0.025)
parts += [bf, br]
gy = surf.end_y(0, 0.8) or 1.62
rbox("Grille", (0, gy - 0.008, 0.8), (0.62, 0.04, 0.1), mats["trim_gloss"], 0.02, 2)
for k in range(3):
    rbox("GrilleBar", (0, gy + 0.014, 0.77 + k * 0.03), (0.58, 0.008, 0.01), mats["chrome"], 0.003, 1)
rbox("Badge", (0, gy + 0.02, 0.8), (0.1, 0.008, 0.05), mats["chrome"], 0.02)
cy = surf_cab.end_y(0, 1.02) or 1.62
rbox("CowlVent", (0, cy - 0.01, 1.0), (1.1, 0.04, 0.03), mats["trim"], 0.008)
for sx in (-1, 1):
    # Was set 15 mm into the nose, which buried the lens; fit it flush instead.
    x = sx * 0.5
    y, rx, rz = B.fit_front_lamp(surf, x, 0.8, 0.26, 0.14, sx)
    y = y if y is not None else 1.62
    u, l = P.headlamp(f"Headlamp_{'L' if sx < 0 else 'R'}", col, mats, w=0.26, h=0.14, d=0.08, projector=False, side=sx)
    for o in (u, l):
        o.location = (x, y, 0.8)
        o.rotation_euler.x = rx
        o.rotation_euler.z = rz
    parts += [u, l]
    rbox("Indicator", (sx * 0.64, (surf.end_y(sx * 0.64, 0.66) or 1.6) - 0.005, 0.66), (0.08, 0.03, 0.06), mats["lens_amber"] if "lens_amber" in mats else mats["lens"], 0.01)
    x = sx * 0.585
    y, rx, rz = B.fit_rear_lamp(surf, x, 0.72, 0.14, 0.3, sx)      # flush: set deeper, the body hid the indicator
    y = y if y is not None else -1.62
    u, l = P.taillamp(f"Taillamp_{'L' if sx < 0 else 'R'}", col, mats, w=0.14, h=0.3, d=0.06, side=sx)
    for o in (u, l):
        o.location = (x, y, 0.72)
        o.rotation_euler.x = rx
        o.rotation_euler.z = rz
    parts += [u, l]
ty = (surf.end_y(0, 0.95, front=False) or -1.63)
rbox("HatchHandle", (0, ty - 0.01, 0.9), (0.22, 0.02, 0.04), mats["chrome"], 0.008)
fy, ry = 1.72, -1.72

pf = P.number_plate("PlateFront", col, mats, text="RIM 2207")
pf.location = (0, 1.73, 0.4)
pr = P.number_plate("PlateRear", col, mats, text="RIM 2207")
pr.location = (0, (surf.end_y(0, 0.68, front=False) or -1.64) - 0.008, 0.68)
pr.rotation_euler.z = math.pi
parts += [pf, pr]

# ------------------------------------------------------------- side details
for sx in (-1, 1):
    m = P.side_mirror("Mirror", col, mats, paint)
    m.location = ((surf_cab.side_x(1.45, 1.2, sx) or sx * 0.69) + sx * 0.02, 1.45, 1.2)
    if sx < 0:
        mirror_x(m)
    parts.append(m)
    for y in (0.85, 0.45):
        h = P.door_handle("DoorHandle", col, mats, mats["chrome"])
        h.location = ((surf.side_x(y, 0.85, sx) or sx * 0.7), y, 0.85)
        if sx < 0:
            mirror_x(h)
        parts.append(h)
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf, [(1.44, z) for z in [0.4, 0.55, 0.7, 0.85, 0.95]]))
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf, [(0.7, z) for z in [0.95, 0.8, 0.65, 0.5, 0.38]]))
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf, [(-0.6, z) for z in [0.95, 0.8, 0.65, 0.5, 0.38]]))
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf, [(y / 20, 0.38) for y in range(14, -12, -2)]))
fuel = bmesh.new()
P.add_cylinder(fuel, Vector((0, 0, 0)), 0.06, 0.006, 32)
fc = P.new_object("FuelCap", fuel, col, [paint])
fc.location = ((surf.side_x(-1.2, 0.8, -1) or -0.7) - 0.002, -1.2, 0.8)
parts.append(fc)
for x in (-0.36, 0.12):
    wp = P.wiper("Wiper", col, mats, 0.45)
    wp.location = (x, (surf_cab.end_y(x, 1.06) or 1.6) + 0.01, 1.06)
    wp.rotation_euler = (math.radians(-80), 0, 0)
    parts.append(wp)
ex = P.exhaust_tip("Exhaust", col, mats, 0.035, 0.12)
ex.location = (-0.45, -1.62, 0.3)
parts.append(ex)

# ------------------------------------------------------------- interior (right-hand drive, seats over the front axle)
for sx in (-1, 1):
    rbox("SeatCushion", (sx * 0.33, 1.02, 0.96), (0.42, 0.42, 0.1), mats["interior"], 0.04)
    seat_back = rbox("SeatBack", (sx * 0.33, 0.78, 1.26), (0.42, 0.09, 0.54), mats["interior"], 0.04)
    seat_back.rotation_euler.x = math.radians(-10)
    rbox("Headrest", (sx * 0.33, 0.74, 1.6), (0.22, 0.07, 0.12), mats["interior"], 0.03)
for k, y in enumerate((0.05, -0.85)):
    rbox("RearBench", (0, y, 0.78), (1.2, 0.42, 0.1), mats["interior"], 0.04)
    rb = rbox("RearBenchBack", (0, y - 0.24, 1.05), (1.2, 0.09, 0.5), mats["interior"], 0.04)
    rb.rotation_euler.x = math.radians(-10)
rbox("Dashboard", (0, 1.36, 1.1), (1.24, 0.18, 0.14), mats["interior_plastic"], 0.04)
rbox("InstrumentHood", (0.33, 1.3, 1.2), (0.28, 0.1, 0.06), mats["interior_plastic"], 0.03)
sw = bmesh.new()
bmesh.ops.create_circle(sw, segments=32, radius=0.18)
bpy.ops.mesh.primitive_torus_add(major_radius=0.19, minor_radius=0.016, major_segments=40, minor_segments=10,
                                 location=(0.33, 1.2, 1.22), rotation=(math.radians(40), 0, 0))
steer = bpy.context.object
steer.name = "SteeringWheel"
steer.data.materials.append(mats["interior_plastic"])
for o in list(steer.users_collection):
    o.objects.unlink(steer)
col.objects.link(steer)
parts.append(steer)
sw.free()
rbox("Floor", (0, -0.05, 0.6), (1.3, 3.1, 0.02), mats["interior"], 0.0, 1)

# ------------------------------------------------------------- assemble, LODs, export, preview
for o in parts:
    o.parent = None
lods = B.make_lods(parts, root, col)
for w in wheels:
    w.parent = root
vkit_stage.studio(target=(0, 0.0, 0.85), distance=6.4, height=2.0, azimuth=38)
blend = os.path.join(ROOT, "Blender", "Vehicles", NAME + ".blend")
bpy.ops.wm.save_as_mainfile(filepath=blend, copy=True)
vkit_stage.export_fbx(col, os.path.join(ROOT, "Assets", "Art", "Vehicles", NAME, NAME + ".fbx"))
for o in lods[1:]:
    o.hide_render = True
vkit_stage.render(os.path.join(ROOT, "Verification", "Vehicles", NAME + "_rear.png"))
cam = bpy.context.scene.camera
a = math.radians(180 + 30)
cam.location = Vector((6.4 * math.sin(a), -6.4 * math.cos(a), 2.4))
cam.rotation_euler = (Vector((0, -0.1, 0.85)) - cam.location).to_track_quat("-Z", "Y").to_euler()
vkit_stage.render(os.path.join(ROOT, "Verification", "Vehicles", NAME + "_front.png"))
result = {"lod_tris": [sum(len(p.vertices) - 2 for p in o.data.polygons) for o in lods],
          "wheel_tris": sum(len(p.vertices) - 2 for p in wheels[0].data.polygons)}
