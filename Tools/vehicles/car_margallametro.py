"""Margalla Metro: fictional 10.5 m low-entry city bus.

Proportions of the single-deck city buses on Islamabad's main avenues: 10.5 m long, 2.5 m wide,
3.1 m tall, 5.4 m wheelbase, 275/70 R22.5 tyres, two double doors on the left (kerb) side,
right-hand drive. Teal over white; invented livery and route sign.
Run:  blender -b --python Tools/vehicles/car_margallametro.py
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

NAME = "MargallaMetro"
vkit_stage.clear_scene()
mats = vkit_materials.library()
white = vkit_materials.car_paint("Paint Metro white", (0.80, 0.81, 0.80), metallic=0.0)
teal = vkit_materials.car_paint("Paint Metro teal", (0.01, 0.23, 0.25), metallic=0.1)
sign = vkit_materials.simple("Metro route sign", (1.0, 0.55, 0.05), 0.0, 0.4, emission=(1.0, 0.5, 0.05), strength=1.5)
pole_mat = vkit_materials.simple("Metro grab pole", (0.85, 0.62, 0.05), 0.0, 0.35)
seat_mat = vkit_materials.simple("Metro seat blue", (0.04, 0.10, 0.24), 0.0, 0.7)
col = bpy.data.collections.new(NAME)
bpy.context.scene.collection.children.link(col)
root = bpy.data.objects.new(NAME, None)
col.objects.link(root)
parts = []


def rbox(name, center, size, mat, bev=0.02, seg=2):
    bm = bmesh.new()
    P.add_box(bm, Vector((0, 0, 0)), size)
    o = P.new_object(name, bm, col, [mat])
    o.location = center
    P.bevel(o, bev, seg)
    parts.append(o)
    return o


def tube(name, a, b, r, mat, segments=8):
    a, b = Vector(a), Vector(b)
    bm = bmesh.new()
    vs = P.add_cylinder(bm, Vector((0, 0, 0)), r, (b - a).length, segments, 0, "Z")
    bmesh.ops.transform(bm, matrix=Matrix.Translation((a + b) / 2) @ (b - a).to_track_quat("Z", "Y").to_matrix().to_4x4(), verts=vs)
    o = P.new_object(name, bm, col, [mat])
    P.smooth(o, 40)
    parts.append(o)
    return o


# ------------------------------------------------------------- body shell
# Rounded-rectangle rings with rows exactly at the window edges, so the glazing has straight lines.
HL, HW, ZB, ZT = 5.25, 1.25, 0.34, 3.08
SILL, HEADER = 1.36, 2.46                                  # side windows
FRONT_SILL = 1.12
LEVELS = [0.62, 0.92, FRONT_SILL, SILL, 1.90, HEADER, 2.62]


def half_ring(hw, r):
    """(x, z) points of the right half, bottom centre to top centre."""
    pts = [(0.0, ZB), (hw * 0.5, ZB)]
    rb = min(0.10, r)
    pts += [(hw - rb + rb * math.sin(a), ZB + rb - rb * math.cos(a)) for a in [math.radians(d) for d in (0, 30, 60, 90)]]
    pts += [(hw, z) for z in LEVELS]
    rt = 0.26
    pts += [(hw - rt + rt * math.cos(a), ZT - rt + rt * math.sin(a)) for a in [math.radians(d) for d in (0, 18, 36, 54, 72, 90)]]
    pts += [(hw * 0.4, ZT + 0.015), (0.0, ZT + 0.02)]
    return pts


PILLARS = [-4.75, -3.45, -2.15, -0.85, 0.45, 1.75, 3.05, 4.35]     # window posts (y)
POST = 0.07
stations = [(-HL, HW - 0.10), (-HL + 0.05, HW - 0.03), (-HL + 0.16, HW)]
for y in PILLARS:
    stations += [(y - POST, HW), (y + POST, HW)]
for a, b in zip(PILLARS, PILLARS[1:]):
    stations += [((a + b) / 2, HW)]
stations += [(HL - 0.62, HW), (HL - 0.34, HW - 0.015), (HL - 0.14, HW - 0.07), (HL - 0.03, HW - 0.17), (HL, HW - 0.28)]
stations.sort()


def rake(y, z):
    """The front leans back a little above the dashboard."""
    w = max(0.0, min(1.0, (y - (HL - 0.62)) / 0.62))
    return y - w * 0.20 * max(0.0, (z - FRONT_SILL) / (ZT - FRONT_SILL))


bm = bmesh.new()
rings = []
for y, hw in stations:
    h = half_ring(hw, 0.1)
    pts = h + [(-x, z) for x, z in reversed(h[1:-1])]
    rings.append([bm.verts.new((x, rake(y, z), z)) for x, z in pts])
n = len(rings[0])
half_n = len(half_ring(HW, 0.1))
for r0, r1 in zip(rings, rings[1:]):
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((r0[i], r0[j], r1[j], r1[i]))
for ring, flip in ((rings[0], False), (rings[-1], True)):       # ends: strips joining equal heights left-right
    for i in range(half_n - 1):
        a, b = ring[i], ring[i + 1]
        c, d = ring[(n - i - 1) % n], ring[(n - i) % n]
        q = [v for k, v in enumerate((a, b, c, d)) if v not in (a, b, c, d)[:k]]
        if len(q) >= 3:
            bm.faces.new(q[::-1] if flip else q)
bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
body = P.new_object("Body", bm, col, [white, mats["underbody"], teal, mats["glass_tint"], mats["glass"], mats["trim_gloss"]])


def rule(c, nrm):
    if nrm.z < -0.6:
        return 1
    front = c.y > HL - 0.62
    if front and FRONT_SILL < c.z < HEADER:
        return 4                                            # windscreen, wrapping into the corners
    if front and HEADER < c.z < 2.80 and nrm.y > 0.5:
        return 5                                            # black band behind the route sign
    if abs(nrm.x) > 0.7 and SILL < c.z < HEADER and -4.70 < c.y < 4.30:
        return 5 if any(abs(c.y - p) < POST for p in PILLARS) else 3
    if c.z < SILL:
        return 2
    return None


B.assign(body, rule)
P.smooth(body, 30)
parts.append(body)

# ------------------------------------------------------------- wheels
AXLE_F, AXLE_R, TRACK = 2.72, -2.68, 1.06
tyre_w, aspect, rim_in = 275, 70, 22.5
ro = rim_in * 0.0254 / 2 + tyre_w / 1000 * aspect / 100
parts += B.cut_arches(body, [AXLE_F, AXLE_R], HW, 0.57, ro + 0.03, mats["underbody"], col, min_z=ZB + 0.01)
# The cut leaves painted faces exactly where the arch liners sit; give both the same dark finish.
B.assign(body, lambda c, nrm: 1 if any(abs(math.hypot(c.y - y, c.z - ro - 0.03) - 0.57) < 0.012 for y in (AXLE_F, AXLE_R))
         and abs(nrm.x) < 0.3 else None)
wheels = []
for tag, y in (("F", AXLE_F), ("R", AXLE_R)):
    for side, sx in (("L", -1), ("R", 1)):
        w, cal, _ = P.wheel_assembly("Wheel_%s%s" % (tag, side), col, mats, tyre_w, aspect, rim_in, 8.25, "steel")
        for o in (w, cal):
            o.location = (sx * TRACK, y, ro)
            o.rotation_euler.z = 0 if sx > 0 else math.pi
            o.parent = root
        wheels.append(w)
        parts.append(cal)

surf = B.Surface(body)
# ------------------------------------------------------------- doors (left side), trims
for y0, y1 in ((3.18, 4.28), (-0.72, 0.38)):
    mid = (y0 + y1) / 2
    rbox("DoorFrame", (-HW - 0.004, mid, 1.45), (0.02, y1 - y0 + 0.06, 2.06), mats["trim_gloss"], 0.006, 1)
    for k in (0, 1):
        yc = y0 + (y1 - y0) * (0.25 + 0.5 * k)
        rbox("DoorGlass", (-HW - 0.016, yc, 1.46), (0.012, (y1 - y0) / 2 - 0.07, 1.90), mats["glass_tint"], 0.004, 1)
        tube("DoorRail", (-HW - 0.035, yc, 1.05), (-HW - 0.035, yc, 1.75), 0.014, pole_mat)
for sx in (-1, 1):
    rbox("Skirt", (sx * (HW + 0.002), 0.0, 0.40), (0.02, 4.10, 0.05), mats["trim"], 0.006, 1)
    rbox("RoofRail", (sx * 0.98, -0.2, 3.09), (0.05, 8.6, 0.04), white, 0.012)
rbox("RoofUnit", (0, -2.4, 3.17), (1.60, 2.30, 0.18), white, 0.05, 3)
rbox("RoofUnitGrille", (0, -2.4, 3.265), (1.20, 1.90, 0.012), mats["trim"], 0.004, 1)
rbox("RoofHatch", (0, 1.8, 3.11), (0.80, 0.80, 0.05), white, 0.015)

# ------------------------------------------------------------- front: bumper, lamps, sign, wipers, mirrors
fy = surf.end_y(0, 0.7) or HL
rbox("BumperFront", (0, HL - 0.03, 0.46), (2.10, 0.14, 0.24), mats["trim"], 0.04, 3)
rbox("BumperRear", (0, -HL + 0.0, 0.46), (2.30, 0.12, 0.24), mats["trim"], 0.04, 3)
rbox("FrontPanel", (0, fy + 0.004, 0.80), (1.10, 0.02, 0.10), mats["trim_gloss"], 0.008)
bpy.context.view_layer.update()
for sx in (-1, 1):
    x, z, w, h = sx * 0.72, 0.80, 0.40, 0.17
    y, rx, rz = B.fit_front_lamp(surf, x, z, w, h, sx)
    u, l = P.headlamp("Headlamp_%s" % ("L" if sx < 0 else "R"), col, mats, w=w, h=h, d=0.10, projector=True, side=sx)
    for o in (u, l):
        o.location = (x, y if y is not None else HL, z)
        o.rotation_euler.x, o.rotation_euler.z = rx, rz
    l["recessed"] = True
    bpy.context.view_layer.update()
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=u.location, rotation=u.rotation_euler)
    cut = bpy.context.object
    cut.scale = (w * 0.97, 0.20, h * 0.95)
    bpy.context.view_layer.objects.active = body
    mod = body.modifiers.new("LampHole", "BOOLEAN")
    mod.operation, mod.solver, mod.object = "DIFFERENCE", "EXACT", cut
    bpy.ops.object.modifier_apply(modifier=mod.name)
    bpy.data.objects.remove(cut, do_unlink=True)
    parts += [u, l]
    ty = surf.end_y(sx * 0.98, 0.95, front=False) or -HL
    u, l = P.taillamp("Taillamp_%s" % ("L" if sx < 0 else "R"), col, mats, w=0.18, h=0.46, d=0.05, side=sx)
    for o in (u, l):
        o.location = (sx * 0.98, ty - 0.008, 0.98)
    parts += [u, l]
    arm = [(sx * 1.08, HL - 0.24, 2.50), (sx * 1.36, HL + 0.06, 2.46), (sx * 1.38, HL + 0.08, 2.24)]
    tube("MirrorArm", arm[0], arm[1], 0.018, mats["trim"])
    tube("MirrorArm", arm[1], arm[2], 0.018, mats["trim"])
    rbox("MirrorShell", (sx * 1.38, HL + 0.09, 2.06), (0.20, 0.08, 0.38), mats["trim"], 0.03, 3)
    rbox("MirrorGlass", (sx * 1.38, HL + 0.048, 2.06), (0.17, 0.004, 0.33), mats["chrome"], 0.001, 1)
    wx = sx * 0.5
    wp = P.wiper("Wiper", col, mats, 0.75)
    wp.location = (wx - 0.4, (surf.end_y(wx, 1.18) or HL) + 0.012, 1.18)
    parts.append(wp)


def text(name, body_text, size, at, facing_back=False, mat=sign):
    c = bpy.data.curves.new(name, "FONT")
    c.body, c.size, c.extrude = body_text, size, 0.001
    c.align_x, c.align_y = "CENTER", "CENTER"
    tmp = bpy.data.objects.new(name + "_tmp", c)
    col.objects.link(tmp)
    me = bpy.data.meshes.new_from_object(tmp.evaluated_get(bpy.context.evaluated_depsgraph_get()))
    bpy.data.objects.remove(tmp, do_unlink=True)
    bpy.data.curves.remove(c)
    me.transform(Matrix.Rotation(0 if facing_back else math.pi, 4, "Z") @ Matrix.Rotation(math.pi / 2, 4, "X"))
    me.materials.clear()
    me.materials.append(mat)
    o = bpy.data.objects.new(name, me)
    o.location = at
    col.objects.link(o)
    parts.append(o)


sy = max(surf.end_y(0, 2.56) or 0, surf.end_y(0, 2.74) or 0)
rbox("SignFront", (0, sy + 0.005, 2.64), (1.70, 0.05, 0.24), mats["trim_gloss"], 0.01, 1)
text("SignText", "11  BLUE AREA", 0.19, (0, sy + 0.033, 2.64))
rbox("RearWindow", (0, -HL - 0.004, 1.92), (1.70, 0.02, 0.86), mats["glass_tint"], 0.03, 2)
rbox("SignRear", (0, -HL - 0.006, 2.56), (0.60, 0.03, 0.22), mats["trim_gloss"], 0.01, 1)
text("SignRearText", "11", 0.19, (0, -HL - 0.024, 2.56), True)
rbox("EngineGrille", (0, -HL - 0.004, 1.02), (1.40, 0.02, 0.44), mats["trim"], 0.01, 1)
for k in range(6):
    rbox("GrilleSlat", (0, -HL - 0.018, 0.86 + k * 0.065), (1.34, 0.012, 0.018), mats["trim_gloss"], 0.004, 1)
pf = P.number_plate("PlateFront", col, mats, text="ICT 0011")
pf.location = (0, HL + 0.045, 0.46)
pr = P.number_plate("PlateRear", col, mats, text="ICT 0011")
pr.location = (0, -HL - 0.065, 0.46)
pr.rotation_euler.z = math.pi
parts += [pf, pr]

# ------------------------------------------------------------- interior
FLOOR = 0.78
rbox("Floor", (0, -0.05, FLOOR), (2.36, 10.0, 0.03), mats["interior_plastic"], 0.0, 1)
rbox("Ceiling", (0, -0.15, 2.92), (2.05, 9.6, 0.03), white, 0.0, 1)
for sx in (-1, 1):
    for y in [-4.3 + 0.86 * k for k in range(9)]:
        if sx < 0 and (-1.0 < y < 0.75 or y > 2.6) or y > 3.0:
            continue                                        # doors and the driver's area
        raised = 0.30 if abs(y - AXLE_R) < 0.75 or abs(y - AXLE_F) < 0.75 else 0.0
        if raised:
            rbox("SeatPlinth", (sx * 0.78, y, FLOOR + 0.15), (0.84, 0.84, 0.30), mats["interior_plastic"], 0.02, 1)
        rbox("SeatBase", (sx * 0.76, y, FLOOR + raised + 0.42), (0.84, 0.42, 0.08), seat_mat, 0.03)
        rbox("SeatBack", (sx * 0.76, y - 0.22, FLOOR + raised + 0.76), (0.84, 0.07, 0.62), seat_mat, 0.03)
    for y in (-3.4, -1.1, 1.2, 2.5):
        tube("GrabPole", (sx * 0.30, y, FLOOR), (sx * 0.30, y, 2.90), 0.018, pole_mat)
    tube("GrabRail", (sx * 0.30, -4.4, 2.62), (sx * 0.30, 2.8, 2.62), 0.016, pole_mat)
rbox("Dashboard", (0, 4.55, 1.16), (2.10, 0.42, 0.22), mats["interior_plastic"], 0.05)
rbox("DriverPartition", (0.70, 3.18, 1.40), (0.98, 0.03, 1.20), mats["interior_plastic"], 0.01, 1)
rbox("DriverSeat", (0.62, 3.70, 1.18), (0.48, 0.46, 0.10), mats["interior"], 0.03)
rbox("DriverSeatPost", (0.62, 3.70, 0.96), (0.30, 0.30, 0.34), mats["interior_plastic"], 0.02, 1)
rbox("DriverSeatBack", (0.62, 3.46, 1.52), (0.46, 0.09, 0.66), mats["interior"], 0.03)
bpy.ops.mesh.primitive_torus_add(major_radius=0.22, minor_radius=0.016, major_segments=36, minor_segments=8,
                                 location=(0.62, 4.24, 1.42), rotation=(math.radians(28), 0, 0))
wheel = bpy.context.object
wheel.name = "SteeringWheel"
wheel.data.materials.append(mats["interior_plastic"])
for c_ in list(wheel.users_collection):
    c_.objects.unlink(wheel)
col.objects.link(wheel)
parts.append(wheel)
driver = vkit_rider.seated("MetroDriver", col, hip=(0, 3.68, 1.31), hands=(0.17, 4.12, 1.50),
                           feet=(0.13, 4.28, 0.84), lean=4, cloth=(0.40, 0.46, 0.52))
driver.location.x = 0.62
parts.append(driver)

# ------------------------------------------------------------- assemble, LODs, export, preview
for o in parts:
    o.parent = None
lods = B.make_lods(parts, root, col)
for w in wheels:
    w.parent = root
vkit_stage.studio(target=(0, 0.0, 1.5), distance=17.0, height=3.0, azimuth=40)
bpy.data.objects["_StudioGround"].scale = (3, 3, 1)
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(ROOT, "Blender", "Vehicles", NAME + ".blend"), copy=True)
vkit_stage.export_fbx(col, os.path.join(ROOT, "Assets", "Art", "Vehicles", NAME, NAME + ".fbx"))
for o in lods[1:]:
    o.hide_render = True
vkit_stage.render(os.path.join(ROOT, "Verification", "Vehicles", NAME + "_rear.png"))
cam = bpy.context.scene.camera
a = math.radians(180 + 40)
cam.location = Vector((17.0 * math.sin(a), -17.0 * math.cos(a), 4.2))
cam.rotation_euler = (Vector((0, 0, 1.45)) - cam.location).to_track_quat("-Z", "Y").to_euler()
vkit_stage.render(os.path.join(ROOT, "Verification", "Vehicles", NAME + "_front.png"))
sys.stdout.write("TRIS body %s wheel %d\n" % ([sum(len(p.vertices) - 2 for p in o.data.polygons) for o in lods],
                                              sum(len(p.vertices) - 2 for p in wheels[0].data.polygons)))
