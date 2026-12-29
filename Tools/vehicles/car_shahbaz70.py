"""Kohsar Shahbaz 70: fictional 70 cc commuter motorbike with rider.

Proportions of the 70 cc bikes that fill Pakistani roads: 1.90 m long, 1.20 m wheelbase,
2.25-17 / 2.50-17 tyres on wire-spoke wheels, long flat seat, red tank with a white flash,
chrome mudguards, leg guard and exhaust. The rider wears a helmet.
Run:  blender -b --python Tools/vehicles/car_shahbaz70.py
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

NAME = "Shahbaz70"
vkit_stage.clear_scene()
mats = vkit_materials.library()
paint = vkit_materials.car_paint("Paint Shahbaz red", (0.42, 0.01, 0.01), metallic=0.2)
flash = vkit_materials.simple("Shahbaz white flash", (0.85, 0.85, 0.83), 0.0, 0.3)
engine_mat = vkit_materials.simple("Shahbaz engine alloy", (0.42, 0.43, 0.44), 0.8, 0.45)
col = bpy.data.collections.new(NAME)
bpy.context.scene.collection.children.link(col)
root = bpy.data.objects.new(NAME, None)
col.objects.link(root)
parts = []


def rbox(name, center, size, mat, bev=0.01, seg=2, pitch=0.0):
    bm = bmesh.new()
    P.add_box(bm, Vector((0, 0, 0)), size)
    o = P.new_object(name, bm, col, [mat])
    o.location = center
    o.rotation_euler.x = math.radians(pitch)
    P.bevel(o, bev, seg)
    parts.append(o)
    return o


def tube(name, pts, r, mat, segments=10):
    """Round tube through a list of points."""
    bm = bmesh.new()
    pts = [Vector(p) for p in pts]
    for a, b in zip(pts, pts[1:]):
        vs = P.add_cylinder(bm, Vector((0, 0, 0)), r, (b - a).length, segments, 0, "Z")
        bmesh.ops.transform(bm, matrix=Matrix.Translation((a + b) / 2) @ (b - a).to_track_quat("Z", "Y").to_matrix().to_4x4(), verts=vs)
    for p in pts[1:-1]:
        s = bmesh.ops.create_uvsphere(bm, u_segments=segments, v_segments=6, radius=r)
        bmesh.ops.translate(bm, vec=p, verts=s["verts"])
    o = P.new_object(name, bm, col, [mat])
    P.smooth(o, 45)
    parts.append(o)
    return o


# ------------------------------------------------------------- wheels
AXLE_F, AXLE_R = 0.62, -0.58
RIM_IN = 17
rr = RIM_IN * 0.0254 / 2


def spoke_wheel(name, y, width_mm):
    """Tyre, chrome rim and 28 wire spokes round a drum hub, one mesh, axle along X."""
    t, ro = P.tyre(name + "_tyre", col, mats, width_mm, 100, RIM_IN, steps=96)
    bm = bmesh.new()
    hw = width_mm / 1000 * 0.36
    P.revolve(bm, [(-hw, rr + 0.010), (-hw + 0.004, rr - 0.002), (0, rr - 0.012), (hw - 0.004, rr - 0.002), (hw, rr + 0.010),
                   (hw - 0.003, rr + 0.012), (0, rr + 0.004), (-hw + 0.003, rr + 0.012), (-hw, rr + 0.010)], 64)
    rim_o = P.new_object(name + "_rim", bm, col, [mats["chrome"]])
    P.smooth(rim_o, 40)
    bm = bmesh.new()
    P.revolve(bm, [(-0.05, 0.0), (-0.05, 0.05), (-0.035, 0.062), (0.035, 0.062), (0.05, 0.05), (0.05, 0.0)], 32)
    hub = P.new_object(name + "_hub", bm, col, [engine_mat])
    P.smooth(hub, 40)
    bm = bmesh.new()
    for i in range(28):
        a0 = i * math.tau / 28
        a1 = a0 + (0.35 if i % 4 < 2 else -0.35)
        x = 0.032 if i % 2 else -0.032
        a = Vector((x, 0.058 * math.cos(a1), 0.058 * math.sin(a1)))
        b = Vector((0, (rr - 0.008) * math.cos(a0), (rr - 0.008) * math.sin(a0)))
        vs = P.add_cylinder(bm, Vector((0, 0, 0)), 0.0016, (b - a).length, 4, 0, "Z")
        bmesh.ops.transform(bm, matrix=Matrix.Translation((a + b) / 2) @ (b - a).to_track_quat("Z", "Y").to_matrix().to_4x4(), verts=vs)
    spokes = P.new_object(name + "_spokes", bm, col, [mats["chrome"]])
    bpy.ops.object.select_all(action="DESELECT")
    for o in (t, rim_o, hub, spokes):
        o.select_set(True)
    bpy.context.view_layer.objects.active = t
    bpy.ops.object.join()
    t.name = t.data.name = name
    t.location = (0, y, ro)
    t.parent = root
    return t, ro


wf, ro_f = spoke_wheel("Wheel_F", AXLE_F, 57)
wr, ro_r = spoke_wheel("Wheel_R", AXLE_R, 64)
wheels = [wf, wr]


def mudguard(y, zc, r, a0, a1, half, mat):
    bm = bmesh.new()
    rows = []
    for i in range(25):
        a = math.radians(a0 + (a1 - a0) * i / 24)
        rows.append([bm.verts.new((x, y + (r - d) * math.cos(a), zc + (r - d) * math.sin(a)))
                     for x, d in ((-half, 0.022), (-half * 0.7, 0.004), (0, 0.0), (half * 0.7, 0.004), (half, 0.022))])
    for q0, q1 in zip(rows, rows[1:]):
        for k in range(4):
            bm.faces.new((q0[k], q0[k + 1], q1[k + 1], q1[k]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    o = P.new_object("Mudguard", bm, col, [mat])
    o.modifiers.new("Solid", "SOLIDIFY").thickness = 0.003
    P.smooth(o, 40)
    parts.append(o)


mudguard(AXLE_F, ro_f, ro_f + 0.030, 25, 170, 0.042, mats["chrome"])
mudguard(AXLE_R, ro_r, ro_r + 0.035, 20, 178, 0.048, mats["chrome"])

# ------------------------------------------------------------- frame, fork, swing arm
HEAD = Vector((0, 0.36, 0.80))                              # steering head
for sx in (-1, 1):
    tube("Fork", [(sx * 0.062, AXLE_F, ro_f), (sx * 0.062, 0.34, 0.86)], 0.014, mats["chrome"])
    tube("SwingArm", [(sx * 0.062, AXLE_R, ro_r), (sx * 0.055, -0.12, 0.34)], 0.013, mats["trim"])
    tube("Shock", [(sx * 0.085, AXLE_R + 0.01, ro_r + 0.03), (sx * 0.09, -0.46, 0.68)], 0.021, mats["chrome"])
    tube("RearFrame", [(sx * 0.07, -0.05, 0.62), (sx * 0.085, -0.46, 0.68), (sx * 0.07, -0.80, 0.70)], 0.011, mats["trim"])
    tube("LegGuard", [(sx * 0.05, 0.22, 0.40), (sx * 0.24, 0.27, 0.44), (sx * 0.24, 0.27, 0.62), (sx * 0.04, 0.30, 0.70)], 0.010, mats["chrome"])
    tube("Footrest", [(0, 0.03, 0.27), (sx * 0.21, 0.03, 0.27)], 0.009, mats["trim"])
    tube("FootPeg", [(sx * 0.13, 0.03, 0.272), (sx * 0.21, 0.03, 0.272)], 0.015, mats["rubber"])
tube("AxleF", [(-0.075, AXLE_F, ro_f), (0.075, AXLE_F, ro_f)], 0.009, mats["steel_wheel"])
tube("AxleR", [(-0.10, AXLE_R, ro_r), (0.10, AXLE_R, ro_r)], 0.009, mats["steel_wheel"])
tube("ForkCrown", [(-0.07, 0.355, 0.82), (0.07, 0.355, 0.82)], 0.018, mats["trim"])
tube("TopTube", [HEAD, (0, 0.05, 0.70), (0, -0.30, 0.64)], 0.022, mats["trim"])
tube("DownTube", [HEAD, (0, 0.24, 0.42), (0, 0.05, 0.28)], 0.018, mats["trim"])
tube("SeatTube", [(0, -0.10, 0.66), (0, -0.12, 0.32), (0, 0.05, 0.28)], 0.018, mats["trim"])

# ------------------------------------------------------------- engine, exhaust, chain case
bm = bmesh.new()
P.add_box(bm, Vector((0, 0.03, 0.36)), (0.17, 0.26, 0.16))
P.add_cylinder(bm, Vector((0.095, 0.08, 0.36)), 0.075, 0.03, 32, 0, "X")
P.add_cylinder(bm, Vector((-0.095, 0.02, 0.36)), 0.070, 0.03, 32, 0, "X")
crank = P.new_object("Engine", bm, col, [engine_mat])
P.bevel(crank, 0.012, 2)
parts.append(crank)
for k in range(7):                                          # finned, nearly horizontal cylinder
    rbox("Fin", (0, 0.185 + k * 0.018, 0.375 + k * 0.004), (0.125, 0.007, 0.115), engine_mat, 0.003, 1)
rbox("CylinderHead", (0, 0.315, 0.402), (0.11, 0.03, 0.10), engine_mat, 0.008)
rbox("Carburettor", (0, 0.10, 0.49), (0.05, 0.07, 0.07), engine_mat, 0.01)
tube("Header", [(0.03, 0.31, 0.35), (0.08, 0.30, 0.26), (0.105, 0.10, 0.22), (0.115, -0.10, 0.24)], 0.014, mats["chrome"])
tube("Silencer", [(0.115, -0.08, 0.238), (0.135, -0.72, 0.33)], 0.034, mats["chrome"], 20)
rbox("ChainCase", (-0.085, -0.28, 0.32), (0.022, 0.56, 0.10), mats["trim"], 0.02)

# ------------------------------------------------------------- tank, seat, side panels
tank = B.loft("Body", col, [dict(y=-0.06, hw=0.075, zb=0.66, zt=0.78), dict(y=0.00, hw=0.105, zb=0.645, zt=0.825),
                            dict(y=0.14, hw=0.125, zb=0.65, zt=0.865), dict(y=0.26, hw=0.115, zb=0.67, zt=0.865),
                            dict(y=0.33, hw=0.075, zb=0.70, zt=0.835)], [paint, flash], n=48, exponent=2.8, step=0.015)
B.assign(tank, lambda c, n: 1 if abs(n.x) > 0.75 and 0.735 < c.z < 0.775 else None)
parts.append(tank)
tube("FuelCap", [(0, 0.17, 0.855), (0, 0.17, 0.878)], 0.030, mats["chrome"], 24)
seat = B.loft("Seat", col, [dict(y=-0.72, hw=0.10, zb=0.715, zt=0.775), dict(y=-0.68, hw=0.125, zb=0.71, zt=0.80),
                            dict(y=-0.20, hw=0.125, zb=0.69, zt=0.785), dict(y=-0.05, hw=0.10, zb=0.69, zt=0.775),
                            dict(y=-0.02, hw=0.08, zb=0.70, zt=0.76)], [mats["interior"]], n=40, exponent=3.5, step=0.03)
parts.append(seat)
tube("SeatStrap", [(-0.127, -0.40, 0.75), (0, -0.40, 0.797), (0.127, -0.40, 0.75)], 0.006, mats["chrome"])
for sx in (-1, 1):
    rbox("SidePanel", (sx * 0.085, -0.17, 0.56), (0.03, 0.24, 0.16), paint, 0.018, 3)
    rbox("SideFlash", (sx * 0.101, -0.17, 0.56), (0.004, 0.17, 0.025), flash, 0.0015, 1)
tube("GrabRail", [(-0.11, -0.62, 0.75), (-0.10, -0.80, 0.80), (0.10, -0.80, 0.80), (0.11, -0.62, 0.75)], 0.009, mats["chrome"])

# ------------------------------------------------------------- handlebar, lamps, plates
GRIP = Vector((0.31, 0.24, 1.00))
tube("Handlebar", [(-GRIP.x, GRIP.y, GRIP.z), (-0.19, 0.30, 1.01), (-0.06, 0.34, 0.90), (0.06, 0.34, 0.90),
                   (0.19, 0.30, 1.01), (GRIP.x, GRIP.y, GRIP.z)], 0.011, mats["chrome"])
for sx in (-1, 1):
    tube("Grip", [(sx * 0.23, 0.280, 1.007), (sx * (GRIP.x + 0.02), GRIP.y - 0.01, GRIP.z)], 0.017, mats["rubber"])
    tube("MirrorStalk", [(sx * 0.20, 0.30, 1.01), (sx * 0.25, 0.30, 1.16)], 0.005, mats["chrome"])
    rbox("Mirror", (sx * 0.27, 0.305, 1.18), (0.11, 0.02, 0.075), mats["trim"], 0.009)
    rbox("MirrorGlass", (sx * 0.27, 0.293, 1.18), (0.095, 0.003, 0.06), mats["chrome"], 0.001, 1)
    tube("IndicatorStalk", [(0, 0.42, 0.80), (sx * 0.15, 0.42, 0.80)], 0.006, mats["trim"])
    rbox("Indicator", (sx * 0.17, 0.42, 0.80), (0.05, 0.05, 0.045), mats["lens_amber"], 0.012)
    tube("IndicatorStalk", [(0, -0.80, 0.62), (sx * 0.13, -0.80, 0.62)], 0.006, mats["trim"])
    rbox("Indicator", (sx * 0.15, -0.80, 0.62), (0.05, 0.05, 0.045), mats["lens_amber"], 0.012)
bm = bmesh.new()                                            # round headlamp bowl, open to the front
P.revolve(bm, [(0.0, 0.082), (-0.05, 0.078), (-0.10, 0.045), (-0.115, 0.0)], 32)
bowl = P.new_object("LampBowl", bm, col, [paint])
bowl.rotation_euler.z = math.pi / 2                         # +X -> +Y (forward)
bowl.location = (0, 0.485, 0.84)
P.smooth(bowl, 40)
parts.append(bowl)
for nm, r, y, mat in (("LampReflector", 0.074, 0.470, mats["reflector"]), ("LampBulb", 0.020, 0.478, mats["led_white"]),
                      ("Headlamp_C_lens", 0.080, 0.488, mats["lens"])):
    tube(nm, [(0, y - 0.004, 0.84), (0, y + 0.004, 0.84)], r, mat, 32)
rbox("Speedometer", (0, 0.40, 0.935), (0.10, 0.05, 0.06), mats["trim"], 0.02)
rbox("TailBracket", (0, -0.80, 0.665), (0.07, 0.10, 0.02), mats["trim"], 0.004, 1)
u, l = P.taillamp("Taillamp_C", col, mats, w=0.11, h=0.07, d=0.05)
for o in (u, l):
    o.location = (0, -0.885, 0.665)
parts += [u, l]
pr = P.number_plate("PlateRear", col, mats, w=0.20, h=0.12)
pr.location = (0, -0.90, 0.545)
pr.rotation_euler.z = math.pi
parts.append(pr)
tube("PlateBracket", [(0, -0.82, 0.66), (0, -0.892, 0.56)], 0.008, mats["trim"])

# ------------------------------------------------------------- rider
parts.append(vkit_rider.seated("ShahbazRider", col, hip=(0, -0.17, 0.90), hands=(0.275, 0.25, 1.02),
                               feet=(0.17, 0.05, 0.285), lean=14, cloth=(0.30, 0.38, 0.45), helmet=(0.62, 0.60, 0.56)))

# ------------------------------------------------------------- assemble, LODs, export, preview
for o in parts:
    o.parent = None
P.plate_anchors(parts, root, col)
lods = B.make_lods(parts, root, col)
for w in wheels:
    w.parent = root
vkit_stage.studio(target=(0, 0.0, 0.85), distance=4.6, height=0.9, azimuth=50)
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(ROOT, "Blender", "Vehicles", NAME + ".blend"), copy=True)
vkit_stage.export_fbx(col, os.path.join(ROOT, "Assets", "Art", "Vehicles", NAME, NAME + ".fbx"))
for o in lods[1:]:
    o.hide_render = True
vkit_stage.render(os.path.join(ROOT, "Verification", "Vehicles", NAME + "_rear.png"))
cam = bpy.context.scene.camera
a = math.radians(180 + 50)
cam.location = Vector((4.6 * math.sin(a), -4.6 * math.cos(a), 1.5))
cam.rotation_euler = (Vector((0, 0, 0.85)) - cam.location).to_track_quat("-Z", "Y").to_euler()
vkit_stage.render(os.path.join(ROOT, "Verification", "Vehicles", NAME + "_front.png"))
sys.stdout.write("TRIS body %s wheel %d\n" % ([sum(len(p.vertices) - 2 for p in o.data.polygons) for o in lods],
                                              sum(len(p.vertices) - 2 for p in wheels[0].data.polygons)))
