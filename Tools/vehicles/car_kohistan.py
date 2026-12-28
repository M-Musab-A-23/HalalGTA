"""Kohsar Kohistan: fictional five-seat crossover SUV.

Proportions of the compact SUVs popular in Pakistan: 4.48 m long, 1.85 m wide,
1.65 m tall, 2.67 m wheelbase, 225/60 R17 alloys, black arch cladding, roof rails.
Run inside Blender: exec(open(r"D:/HalalGTA/Tools/vehicles/car_kohistan.py").read())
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

NAME = "Kohistan"
vkit_stage.clear_scene()
mats = vkit_materials.library()
paint = vkit_materials.car_paint("Paint Kohistan deep blue", (0.025, 0.06, 0.15), metallic=0.65)
col = bpy.data.collections.new(NAME)
bpy.context.scene.collection.children.link(col)
root = bpy.data.objects.new(NAME, None)
col.objects.link(root)
parts = []


# ------------------------------------------------------------- lower body
lower = [dict(y=-2.24, hw=0.74, zb=0.53, zt=1.0), dict(y=-2.19, hw=0.86, zb=0.43, zt=1.06),
         dict(y=-2.05, hw=0.915, zb=0.39, zt=1.085), dict(y=0.90, hw=0.925, zb=0.38, zt=1.06),
         dict(y=1.12, hw=0.925, zb=0.38, zt=1.03), dict(y=1.85, hw=0.91, zb=0.39, zt=1.025),
         dict(y=2.12, hw=0.86, zb=0.44, zt=1.0), dict(y=2.24, hw=0.72, zb=0.53, zt=0.95)]
body = B.loft("Body", col, lower, [paint, mats["underbody"]], n=80, exponent=4.5, taper=0.0, step=0.03)
B.assign(body, lambda c, n: 1 if n.z < -0.6 else None)

# ------------------------------------------------------------- cabin / greenhouse
BELT = 1.06
cabin_ctl = [dict(y=-2.215, hw=0.85, zb=1.0, zt=1.04), dict(y=-2.19, hw=0.86, zb=1.0, zt=1.38),
             dict(y=-2.02, hw=0.87, zb=1.02, zt=1.62), dict(y=-1.80, hw=0.87, zb=1.04, zt=1.655),
             dict(y=0.10, hw=0.87, zb=1.05, zt=1.66), dict(y=0.35, hw=0.87, zb=1.05, zt=1.63),
             dict(y=1.12, hw=0.86, zb=1.0, zt=1.07), dict(y=1.18, hw=0.855, zb=1.0, zt=1.01)]
TAPER = 0.16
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
        return 1 if abs(c.x) < hw - 0.09 and 0.42 < c.y < 1.09 else None
    if n.y < -0.3 and c.y < -1.95:                                 # tailgate glass
        return 1 if abs(c.x) < hw - 0.13 and 1.12 < c.z < 1.56 else None
    if c.z < zb + 0.04 or c.z > zt - 0.05:
        return None
    if abs(n.x) > 0.55:                                            # side glass
        front = -0.14 < c.y < 1.03
        rear = -1.10 < c.y < -0.24
        quarter = -1.95 < c.y < -1.22 and c.z < zt - 0.08
        return 1 if (front or rear or quarter) else None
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
tyre_w, aspect, rim_in = 225, 60, 17
ro = rim_in * 0.0254 / 2 + tyre_w / 1000 * aspect / 100
AXLE_F, AXLE_R, TRACK = 1.34, -1.33, 0.80
parts += B.cut_arches(body, [AXLE_F, AXLE_R], 0.925, 0.40, ro + 0.03, mats["underbody"], col, min_z=0.38)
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


# ------------------------------------------------------------- arch cladding, skirts, roof rails
for y0 in (AXLE_F, AXLE_R):
    for sx in (-1, 1):
        bm = bmesh.new()
        outer, inner = [], []
        for i in range(33):
            a = math.radians(-8 + 196 * i / 32)
            for r, store in ((0.475, outer), (0.40, inner)):
                yy, zz = y0 + r * math.cos(a), ro + 0.03 + r * math.sin(a)
                x = surf.side_x(yy, max(zz, 0.4), sx) or sx * 0.92
                store.append(bm.verts.new((x + sx * 0.012, yy, zz)))
        for i in range(32):
            q = (outer[i], outer[i + 1], inner[i + 1], inner[i])
            bm.faces.new(q if sx > 0 else q[::-1])
        cl = P.new_object("ArchCladding", bm, col, [mats["trim"]])
        sol = cl.modifiers.new("Thickness", "SOLIDIFY")
        sol.thickness = 0.025
        parts.append(cl)
    pass
for sx in (-1, 1):
    rbox("SideCladding", ((surf.side_x(0.0, 0.46, sx) or sx * 0.92) + sx * 0.012, 0.0, 0.46),
         (0.03, 1.72, 0.12), mats["trim"], 0.02)
    rail_x = sx * 0.6
    top = surf_cab.top_z(rail_x, -0.6) or 1.64
    rbox("RoofRail", (rail_x, -0.65, top + 0.045), (0.035, 2.1, 0.022), mats["chrome"], 0.01)
    for y in (-1.6, -0.65, 0.3):
        t = surf_cab.top_z(rail_x, y) or 1.64
        rbox("RailFoot", (rail_x, y, t + 0.02), (0.04, 0.12, 0.04), mats["trim"], 0.012)
rbox("RoofSpoiler", (0, -2.1, (surf_cab.top_z(0, -2.0) or 1.62) + 0.005), (1.3, 0.2, 0.035), paint, 0.015)

# ------------------------------------------------------------- bumpers, grille, lamps
bf = B.loft("BumperFront", col, [dict(y=1.72, hw=0.93, zb=0.40, zt=0.72), dict(y=2.08, hw=0.88, zb=0.41, zt=0.74),
                                   dict(y=2.26, hw=0.76, zb=0.43, zt=0.74), dict(y=2.31, hw=0.58, zb=0.45, zt=0.72)],
            [paint], n=56, exponent=5.0, step=0.025)
br = B.loft("BumperRear", col, [dict(y=-2.30, hw=0.62, zb=0.45, zt=0.74), dict(y=-2.24, hw=0.80, zb=0.43, zt=0.76),
                                  dict(y=-2.06, hw=0.90, zb=0.41, zt=0.76), dict(y=-1.80, hw=0.93, zb=0.40, zt=0.74)],
            [paint], n=56, exponent=5.0, step=0.025)
parts += [bf, br]
rbox("SkidPlateFront", (0, 2.28, 0.47), (0.9, 0.06, 0.1), mats["alloy"], 0.03)
rbox("SkidPlateRear", (0, -2.28, 0.48), (0.9, 0.06, 0.09), mats["alloy"], 0.03)
gy = surf.end_y(0, 0.84) or 2.18
rbox("Grille", (0, gy - 0.01, 0.84), (0.62, 0.06, 0.17), mats["trim_gloss"], 0.05, 3)
for k in range(5):
    rbox("GrilleBar", (0, gy + 0.024, 0.775 + k * 0.032), (0.56, 0.01, 0.012), mats["chrome"], 0.004, 1)
rbox("Badge", (0, gy + 0.034, 0.84), (0.12, 0.008, 0.07), mats["chrome"], 0.025)
for sx in (-1, 1):
    # Crossover-sized lamps (0.40 x 0.16 m) on the flat part of the nose, between the grille
    # (half-width 0.31 m) and the point where the nose turns back (x ~0.72 m), so the lens sits
    # flush everywhere. Centre 0.86 m keeps the top under the bonnet roll-over.
    # Checked by Tools/vehicles/check_fit.py.
    x, lw, lh, lz = sx * 0.52, 0.40, 0.16, 0.86
    y, rx, rz = B.fit_front_lamp(surf, x, lz, lw, lh, sx)
    y = y if y is not None else 2.15
    u, l = P.headlamp(f"Headlamp_{'L' if sx < 0 else 'R'}", col, mats, w=lw, h=lh, d=0.14, projector=True, side=sx)
    for o in (u, l):
        o.location = (x, y, lz)
        o.rotation_euler.x = rx
        o.rotation_euler.z = rz
    parts += [u, l]
    rbox("FogLamp", (sx * 0.72, 2.25, 0.56), (0.16, 0.05, 0.06), mats["lens"], 0.02)
    x = sx * 0.66
    y, rx, rz = B.fit_rear_lamp(surf, x, 0.9, 0.34, 0.12, sx)      # flush: set deeper, the body hid the indicator
    y = y if y is not None else -2.2
    u, l = P.taillamp(f"Taillamp_{'L' if sx < 0 else 'R'}", col, mats, w=0.34, h=0.12, d=0.07, side=sx)
    for o in (u, l):
        o.location = (x, y, 0.9)
        o.rotation_euler.x = rx
        o.rotation_euler.z = rz
    parts += [u, l]
    rbox("RearReflector", (sx * 0.78, -2.28, 0.6), (0.14, 0.03, 0.035), mats["lens_red"], 0.008)
rbox("TailgateChrome", (0, (surf.end_y(0, 1.02, front=False) or -2.2) - 0.006, 1.02), (0.7, 0.012, 0.03), mats["chrome"], 0.008)
fy, ry = 2.31, -2.30

pf = P.number_plate("PlateFront", col, mats, text="ICT 3344")
pf.location = (0, 2.33, 0.62)
pr = P.number_plate("PlateRear", col, mats, text="ICT 3344")
pr.location = (0, (surf.end_y(0, 0.9, front=False) or -2.2) - 0.008, 0.9)
pr.rotation_euler.z = math.pi
parts += [pf, pr]

# ------------------------------------------------------------- side details
for sx in (-1, 1):
    m = P.side_mirror("Mirror", col, mats, paint)
    m.location = ((surf_cab.side_x(0.9, 1.1, sx) or sx * 0.86) - sx * 0.02, 0.9, 1.1)
    if sx < 0:
        mirror_x(m)
    parts.append(m)
    for y in (0.3, -0.72):
        h = P.door_handle("DoorHandle", col, mats, mats["chrome"])
        h.location = ((surf.side_x(y, 1.0, sx) or sx * 0.92), y, 1.0)
        if sx < 0:
            mirror_x(h)
        parts.append(h)
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf, [(1.06, z) for z in [0.78, 0.88, 0.98, 1.06]]))
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf, [(-0.19, z) for z in [0.48, 0.62, 0.78, 0.92, 1.06]]))
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf, [(-1.18, z) for z in [1.06, 0.96, 0.86, 0.80]]))
parts.append(B.side_line("DoorGaps", col, mats["rubber_seal"], surf, [(y / 20, 0.47) for y in range(20, -22, -2)]))
fuel = bmesh.new()
P.add_cylinder(fuel, Vector((0, 0, 0)), 0.06, 0.006, 32)
fc = P.new_object("FuelCap", fuel, col, [paint])
fc.location = ((surf.side_x(-1.75, 0.98, 1) or 0.92) + 0.002, -1.75, 0.98)
parts.append(fc)
for x in (-0.45, 0.08):
    wp = P.wiper("Wiper", col, mats, 0.55)
    wp.location = (x, 1.12, 1.03)
    wp.rotation_euler = (math.radians(-28), 0, 0)
    parts.append(wp)
ex = P.exhaust_tip("Exhaust", col, mats, 0.035, 0.12)
ex.location = (-0.55, -2.3, 0.44)
parts.append(ex)
parts += B.bonnet_lines(col, mats["rubber_seal"], surf, 1.16, 2.14, 0.8)

# ------------------------------------------------------------- interior (right-hand drive)
for sx in (-1, 1):
    rbox("SeatCushion", (sx * 0.4, 0.1, 0.66), (0.46, 0.48, 0.12), mats["interior"], 0.04)
    seat_back = rbox("SeatBack", (sx * 0.4, -0.17, 0.98), (0.44, 0.1, 0.58), mats["interior"], 0.04)
    seat_back.rotation_euler.x = math.radians(-12)
    rbox("Headrest", (sx * 0.4, -0.22, 1.34), (0.24, 0.08, 0.14), mats["interior"], 0.03)
rbox("RearBench", (0, -0.85, 0.68), (1.48, 0.48, 0.12), mats["interior"], 0.04)
rb = rbox("RearBenchBack", (0, -1.12, 0.98), (1.48, 0.1, 0.56), mats["interior"], 0.04)
rb.rotation_euler.x = math.radians(-14)
rbox("Dashboard", (0, 0.86, 1.0), (1.62, 0.36, 0.2), mats["interior_plastic"], 0.04)
rbox("InstrumentHood", (0.42, 0.76, 1.12), (0.34, 0.14, 0.07), mats["interior_plastic"], 0.03)
sw = bmesh.new()
bmesh.ops.create_circle(sw, segments=32, radius=0.18)
torus = bpy.data.meshes.new("Steering")
bpy.ops.mesh.primitive_torus_add(major_radius=0.18, minor_radius=0.016, major_segments=40, minor_segments=10,
                                 location=(0.42, 0.6, 1.08), rotation=(math.radians(62), 0, 0))
steer = bpy.context.object
steer.name = "SteeringWheel"
steer.data.materials.append(mats["interior_plastic"])
for o in list(steer.users_collection):
    o.objects.unlink(steer)
col.objects.link(steer)
parts.append(steer)
sw.free()
rbox("Floor", (0, -0.3, 0.46), (1.68, 3.2, 0.02), mats["interior"], 0.0, 1)

# ------------------------------------------------------------- assemble, LODs, export, preview
for o in parts:
    o.parent = None
lods = B.make_lods(parts, root, col)
for w in wheels:
    w.parent = root
vkit_stage.studio(target=(0, 0.15, 0.6), distance=7.6, height=1.8, azimuth=38)
blend = os.path.join(ROOT, "Blender", "Vehicles", NAME + ".blend")
bpy.ops.wm.save_as_mainfile(filepath=blend, copy=True)
vkit_stage.export_fbx(col, os.path.join(ROOT, "Assets", "Art", "Vehicles", NAME, NAME + ".fbx"))
for o in lods[1:]:
    o.hide_render = True
vkit_stage.render(os.path.join(ROOT, "Verification", "Vehicles", NAME + "_rear.png"))
cam = bpy.context.scene.camera
a = math.radians(180 + 30)
cam.location = Vector((7.6 * math.sin(a), -7.6 * math.cos(a), 2.4))
cam.rotation_euler = (Vector((0, -0.2, 0.6)) - cam.location).to_track_quat("-Z", "Y").to_euler()
vkit_stage.render(os.path.join(ROOT, "Verification", "Vehicles", NAME + "_front.png"))
result = {"lod_tris": [sum(len(p.vertices) - 2 for p in o.data.polygons) for o in lods],
          "wheel_tris": sum(len(p.vertices) - 2 for p in wheels[0].data.polygons)}
