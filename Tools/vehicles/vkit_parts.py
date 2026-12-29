"""Reusable vehicle parts: tyres, rims, brakes, lamps and small exterior details.

Conventions: metres, vehicle forward = +Y, up = +Z, wheel axle along X.
Parts are built with their outer face toward +X; mirror for the left side.
"""
import math
import bmesh
import bpy
from mathutils import Matrix, Vector

AXIS_X = Vector((1, 0, 0))


# ---------------------------------------------------------------- helpers
def new_object(name, bm, collection, materials):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for m in materials:
        me.materials.append(m)
    obj = bpy.data.objects.new(name, me)
    collection.objects.link(obj)
    return obj


def smooth(obj, angle=35):
    for p in obj.data.polygons:
        p.use_smooth = True
    mod = obj.modifiers.new("Smooth by angle", "NODES") if False else None
    obj.data.set_sharp_from_angle(angle=math.radians(angle))
    return obj


def bevel(obj, width, segments=2):
    mod = obj.modifiers.new("Bevel", "BEVEL")
    mod.width = width
    mod.segments = segments
    mod.limit_method = "ANGLE"
    obj.modifiers.new("Weighted normals", "WEIGHTED_NORMAL").keep_sharp = True
    return obj


def revolve(bm, profile, steps, mat_index=0, closed=True):
    """Spin an (x, r) profile around the X axis. Returns the new faces."""
    verts = [bm.verts.new((x, 0.0, r)) for x, r in profile]
    edges = [bm.edges.new((verts[i], verts[i + 1])) for i in range(len(verts) - 1)]
    res = bmesh.ops.spin(bm, geom=verts + edges, cent=(0, 0, 0), axis=AXIS_X,
                         angle=math.tau, steps=steps, use_merge=closed)
    faces = [f for f in res["geom_last"] if isinstance(f, bmesh.types.BMFace)]
    faces = [f for f in bm.faces]
    for f in bm.faces:
        if f.material_index == 0 and mat_index:
            f.material_index = mat_index
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)
    return faces


def add_box(bm, center, size, mat_index=0, rot=None):
    res = bmesh.ops.create_cube(bm, size=1.0)
    vs = res["verts"]
    m = Matrix.Diagonal((*size, 1.0))
    if rot is not None:
        m = rot.to_4x4() @ m
    bmesh.ops.transform(bm, matrix=Matrix.Translation(center) @ m, verts=vs)
    for f in {f for v in vs for f in v.link_faces}:
        f.material_index = mat_index
    return vs


def open_face(bm, verts, normal):
    """Remove the face of a box (given by its verts) that points along `normal`."""
    faces = {f for v in verts for f in v.link_faces}
    doomed = [f for f in faces if f.normal.dot(Vector(normal)) > 0.9]
    bmesh.ops.delete(bm, geom=doomed, context="FACES_ONLY")


def add_cylinder(bm, center, radius, depth, segments=24, mat_index=0, axis="X"):
    res = bmesh.ops.create_cone(bm, cap_ends=True, segments=segments,
                                radius1=radius, radius2=radius, depth=depth)
    vs = res["verts"]
    rot = {"X": Matrix.Rotation(math.pi / 2, 4, "Y"),
           "Y": Matrix.Rotation(math.pi / 2, 4, "X"),
           "Z": Matrix.Identity(4)}[axis]
    bmesh.ops.transform(bm, matrix=Matrix.Translation(center) @ rot, verts=vs)
    for f in {f for v in vs for f in v.link_faces}:
        f.material_index = mat_index
    return vs


# ---------------------------------------------------------------- tyre
def tyre(name, collection, mats, width_mm=175, aspect=65, rim_in=14, steps=120):
    """Radial tyre with rounded sidewalls, four circumferential grooves and
    staggered lateral sipes. Returns (object, outer_radius)."""
    W = width_mm / 1000.0
    rr = rim_in * 0.0254 / 2
    H = W * aspect / 100.0
    ro = rr + H
    g, gd = 0.008, 0.007                      # groove width, depth
    half = W / 2
    tread = 0.40 * W
    # groove centres across the tread
    gx = [-0.24 * W, -0.08 * W, 0.08 * W, 0.24 * W]
    prof = [(-0.40 * W, rr + 0.004), (-0.47 * W, rr + 0.18 * H), (-half, rr + 0.5 * H),
            (-0.485 * W, rr + 0.82 * H), (-0.45 * W, ro - 0.012), (-tread, ro - 0.002)]
    x = -tread
    for c in gx:
        prof += [(c - g / 2, ro), (c - g / 2 + 0.001, ro - gd), (c + g / 2 - 0.001, ro - gd), (c + g / 2, ro)]
    prof += [(tread, ro - 0.002), (0.45 * W, ro - 0.012), (0.485 * W, rr + 0.82 * H),
             (half, rr + 0.5 * H), (0.47 * W, rr + 0.18 * H), (0.40 * W, rr + 0.004)]
    # insert the flat tread points between groove pairs so ribs stay flat
    bm = bmesh.new()
    revolve(bm, prof, steps)
    # sidewall material for faces whose centre is below the shoulder
    for f in bm.faces:
        c = f.calc_center_median()
        r = math.hypot(c.y, c.z)
        f.material_index = 0 if r > ro - 0.015 else 1
    # lateral sipes: push alternating tread bands inward on every 4th ring pair
    ribs = [(-tread, gx[0]), (gx[1], gx[2]), (gx[3], tread)]
    inner = [(gx[0], gx[1]), (gx[2], gx[3])]
    for v in bm.verts:
        r = math.hypot(v.co.y, v.co.z)
        if r < ro - 0.0005:
            continue
        a = (math.atan2(v.co.z, v.co.y) % math.tau) / math.tau * steps
        k = int(round(a)) % 4
        bands = ribs if k == 0 else inner if k == 2 else []
        for lo, hi in bands:
            if lo + 0.002 < v.co.x < hi - 0.002:
                v.co.y *= (r - 0.004) / r
                v.co.z *= (r - 0.004) / r
    obj = new_object(name, bm, collection, [mats["rubber"], mats["rubber_side"]])
    smooth(obj, 40)
    return obj, ro


# ---------------------------------------------------------------- rims
def rim(name, collection, mats, rim_in=14, width_in=5.5, style="alloy5", steps=72):
    """Rim with barrel, flanges, spokes or steel face, hub and lug nuts.
    Outer face toward +X."""
    rr = rim_in * 0.0254 / 2
    w = width_in * 0.0254
    face_x = 0.18 * w
    bm = bmesh.new()
    barrel = [(-w / 2, rr + 0.012), (-w / 2 + 0.006, rr + 0.012), (-w / 2 + 0.012, rr),
              (-w / 2 + 0.02, rr - 0.012), (w / 2 - 0.02, rr - 0.012),
              (w / 2 - 0.012, rr), (w / 2 - 0.006, rr + 0.013), (w / 2 + 0.002, rr + 0.013),
              (w / 2 + 0.002, rr - 0.004), (w / 2 - 0.01, rr - 0.02)]
    revolve(bm, barrel, steps)
    metal = 0
    # Scooter-size rims (8 in rickshaw wheels) need a smaller hub, or it is wider than the barrel.
    small = rim_in < 10
    hub_r = rr * 0.4 if small else 0.075
    flat = rr * 0.2 if small else 0.04
    pcd = rr * 0.32 if small else 0.05
    if style == "steel":
        disc = [(face_x - 0.03, rr - 0.02), (face_x, rr - (0.028 if small else 0.045)), (face_x + 0.004, hub_r + flat),
                (face_x - 0.01, hub_r), (face_x - 0.01, 0.0)]
        revolve(bm, disc, steps)
        # ventilation holes suggested by recessed dark pads
        for i in range(8):
            a = i * math.tau / 8
            r = (rr - (0.028 if small else 0.045) + hub_r + flat) / 2
            add_cylinder(bm, Vector((face_x + 0.003, r * math.cos(a), r * math.sin(a))),
                         0.006 if small else 0.016, 0.004, 16, 1)
        # plastic wheel cover
        cover = [(face_x + 0.006, rr - 0.03), (face_x + 0.022, rr - 0.05), (face_x + 0.035, min(0.12, rr * 0.45)),
                 (face_x + 0.04, 0.0)]
        revolve(bm, cover, steps)
        for f in bm.faces:
            c = f.calc_center_median()
            if c.x > face_x + 0.005 and math.hypot(c.y, c.z) < rr - 0.028:
                f.material_index = 2
    else:
        n = 5 if style == "alloy5" else 10
        sw = 0.05 if n == 5 else 0.022
        hub = [(face_x - 0.02, hub_r + 0.005), (face_x + 0.012, hub_r), (face_x + 0.018, 0.035),
               (face_x + 0.022, 0.0)]
        revolve(bm, hub, 48)
        for i in range(n):
            a = i * math.tau / n
            rot = Matrix.Rotation(a, 3, "X")
            # tapered, slightly dished spoke from hub to barrel
            pts = []
            for t, (r, half, x) in enumerate([(hub_r - 0.005, sw * 0.6, face_x + 0.01),
                                              (rr * 0.6, sw * 0.5, face_x + 0.004),
                                              (rr - 0.006, sw * 0.42, face_x - 0.012)]):
                pts.append([rot @ Vector((x + dx, y, r)) for dx, y in
                            [(0.012, -half), (0.012, half), (-0.015, half), (-0.015, -half)]])
            vs = [[bm.verts.new(p) for p in ring] for ring in pts]
            for j in range(len(vs) - 1):
                for k in range(4):
                    bm.faces.new((vs[j][k], vs[j][(k + 1) % 4], vs[j + 1][(k + 1) % 4], vs[j + 1][k]))
            bm.faces.new(vs[0][::-1])
            bm.faces.new(vs[-1])
    # lug nuts on a 100 mm PCD
    for i in range(4):
        a = i * math.tau / 4 + math.pi / 4
        add_cylinder(bm, Vector((face_x + 0.022, pcd * math.cos(a), pcd * math.sin(a))),
                     0.007 if small else 0.0095, 0.018, 6, 3)
    # centre cap
    add_cylinder(bm, Vector((face_x + 0.024, 0, 0)), 0.03, 0.006, 32, 3 if style != "steel" else 2)
    face_mat = {"alloy5": mats["alloy"], "alloy10": mats["alloy"], "steel": mats["steel_wheel"]}[style]
    obj = new_object(name, bm, collection, [face_mat, mats["trim"], mats["trim"] if style == "steel" else mats["alloy_dark"], mats["chrome"]])
    smooth(obj, 30)
    return obj


def brake(name_disc, name_caliper, collection, mats, rim_in=14):
    rr = rim_in * 0.0254 / 2
    dr = rr * 0.78
    bm = bmesh.new()
    revolve(bm, [(-0.012, 0.06), (-0.012, dr), (0.012, dr), (0.012, 0.06)], 64)
    add_cylinder(bm, Vector((0.02, 0, 0)), 0.065, 0.03, 32, 0)
    disc = new_object(name_disc, bm, collection, [mats["brake_disc"]])
    smooth(disc, 30)
    bm = bmesh.new()
    # caliper body hugging the rear-upper edge of the disc
    for t in range(5):
        a = math.radians(95 + t * 10)
        add_box(bm, Vector((0, dr * 0.92 * math.cos(a), dr * 0.92 * math.sin(a))),
                (0.05, 0.05, 0.06), 0, Matrix.Rotation(a, 3, "X"))
    cal = new_object(name_caliper, bm, collection, [mats["caliper"]])
    bevel(cal, 0.006, 2)
    return disc, cal


def wheel_assembly(prefix, collection, mats, width_mm=175, aspect=65, rim_in=14,
                   rim_width_in=5.5, style="alloy5", side="R"):
    """Tyre + rim + disc joined into one rotating mesh, plus a fixed caliper."""
    t, ro = tyre(prefix + "_tyre", collection, mats, width_mm, aspect, rim_in)
    r = rim(prefix + "_rim", collection, mats, rim_in, rim_width_in, style)
    d, c = brake(prefix + "_disc", prefix + "_caliper", collection, mats, rim_in)
    d.location.x = -rim_width_in * 0.0254 * 0.15
    c.location.x = d.location.x
    for o in (r, d):
        for m in o.modifiers:
            pass
    bpy.ops.object.select_all(action="DESELECT")
    for o in (t, r, d):
        o.select_set(True)
    bpy.context.view_layer.objects.active = t
    bpy.ops.object.join()
    t.name = prefix
    t.data.name = prefix
    bpy.ops.object.transform_apply(location=True, rotation=False, scale=False)
    c.name = prefix + "_caliper"
    if side == "L":
        for o in (t, c):
            o.rotation_euler.z = math.pi
            o.select_set(True)
        bpy.ops.object.select_all(action="DESELECT")
    return t, c, ro


# ---------------------------------------------------------------- lamps
def mirror_mesh(obj):
    """Turn a part into its mirror image across x, keeping outward-facing normals."""
    obj.data.transform(Matrix.Scale(-1, 4, (1, 0, 0)))
    obj.data.flip_normals()


def headlamp(name, collection, mats, w=0.38, h=0.16, d=0.18, projector=True, side=1):
    """Headlamp unit: housing, twin chrome reflectors, projector, LED strip, lens.
    Faces +Y. Origin at lens centre. side = -1 for the left lamp: the mirror image, so that the
    indicator is at the outer end on both sides of the car."""
    bm = bmesh.new()
    bm.normal_update()
    hv = add_box(bm, Vector((0, -d / 2, 0)), (w, d, h), 0)       # housing, open at the front
    bm.normal_update()
    open_face(bm, hv, (0, 1, 0))
    add_box(bm, Vector((0, -d + 0.01, 0)), (w * 0.98, 0.004, h * 0.98), 1)  # chrome back plate
    for i, x in enumerate([-w * 0.24, w * 0.18]):
        rad = h * (0.36 if i == 0 else 0.3)
        res = bmesh.ops.create_uvsphere(bm, u_segments=24, v_segments=12, radius=rad)
        for v in res["verts"]:
            v.co.y = -abs(v.co.y) * 0.8
        bmesh.ops.translate(bm, vec=Vector((x, -0.008, 0)), verts=res["verts"])
        for f in {f for v in res["verts"] for f in v.link_faces}:
            f.material_index = 1
        if projector and i == 0:
            add_cylinder(bm, Vector((x, -0.02, 0)), rad * 0.45, 0.04, 24, 2, "Y")
    add_box(bm, Vector((0, -0.004, -h * 0.4)), (w * 0.85, 0.006, 0.012), 3)   # LED DRL strip
    add_box(bm, Vector((w * 0.42, -0.004, 0)), (0.05, 0.006, h * 0.5), 4)     # indicator
    obj = new_object(name + "_unit", bm, collection,
                     [mats["trim"], mats["reflector"], mats["lens"], mats["led_white"], mats["led_amber"]])
    if side < 0:
        mirror_mesh(obj)
    bevel(obj, 0.004, 1)
    bm = bmesh.new()
    add_box(bm, Vector((0, 0.004, 0)), (w * 1.01, 0.012, h * 1.01), 0)
    lens = new_object(name + "_lens", bm, collection, [mats["lens"]])
    bevel(lens, 0.006, 3)
    return obj, lens


def taillamp(name, collection, mats, w=0.34, h=0.14, d=0.12, side=1):
    """Tail lamp: housing, red tail/brake LED bars, amber indicator, reverse lamp. Faces -Y.
    side = -1 for the left lamp (mirrored, indicator at the outer end)."""
    bm = bmesh.new()
    hv = add_box(bm, Vector((0, d / 2, 0)), (w, d, h), 0)
    bm.normal_update()
    open_face(bm, hv, (0, -1, 0))
    add_box(bm, Vector((0, d - 0.01, 0)), (w * 0.98, 0.004, h * 0.98), 1)
    for k in range(3):
        add_box(bm, Vector((-w * 0.12, 0.003, h * (0.28 - k * 0.28))), (w * 0.62, 0.006, 0.014), 2)
    add_box(bm, Vector((w * 0.34, 0.003, h * 0.2)), (w * 0.22, 0.006, h * 0.32), 3)
    add_box(bm, Vector((w * 0.34, 0.003, -h * 0.22)), (w * 0.22, 0.006, h * 0.3), 4)
    obj = new_object(name + "_unit", bm, collection,
                     [mats["trim"], mats["reflector"], mats["led_red"], mats["led_amber"], mats["led_white"]])
    if side < 0:
        mirror_mesh(obj)
    bevel(obj, 0.004, 1)
    bm = bmesh.new()
    add_box(bm, Vector((0, -0.004, 0)), (w * 1.01, 0.012, h * 1.01), 0)
    lens = new_object(name + "_lens", bm, collection, [mats["lens_red"]])
    bevel(lens, 0.006, 3)
    return obj, lens


# ---------------------------------------------------------------- details
def side_mirror(name, collection, mats, paint):
    bm = bmesh.new()
    add_box(bm, Vector((0.05, 0, 0)), (0.07, 0.04, 0.03), 1)                 # stalk
    shell = add_box(bm, Vector((0.14, 0, 0.01)), (0.17, 0.08, 0.11), 0)       # housing
    for v in shell:
        if v.co.y > 0:
            v.co.x -= 0.015 * (v.co.x - 0.06)
    add_box(bm, Vector((0.14, -0.042, 0.01)), (0.15, 0.004, 0.09), 2)         # glass
    add_box(bm, Vector((0.205, 0.0, 0.01)), (0.012, 0.05, 0.012), 3)          # side repeater
    obj = new_object(name, bm, collection, [paint, mats["trim"], mats["chrome"], mats["led_amber"]])
    bevel(obj, 0.01, 3)
    return obj


def number_plate(name, collection, mats, w=0.52, h=0.11):
    """White plate without lettering. Faces +Y. The game writes each vehicle's own number on it
    (VehiclePlate.cs), at the anchor that plate_anchors() exports."""
    bm = bmesh.new()
    add_box(bm, Vector((0, 0, 0)), (w + 0.02, 0.008, h + 0.02), 1)
    add_box(bm, Vector((0, 0.005, 0)), (w, 0.003, h), 0)
    obj = new_object(name, bm, collection, [mats["plate"], mats["trim"]])
    bevel(obj, 0.003, 1)
    obj["plate"] = [w, h]
    return obj


def plate_anchors(parts, root, collection):
    """An empty at the middle of every plate's face, named after its size in millimetres
    (PlateAnchor_F_520x110: F front, R rear). Call before the parts are joined."""
    for o in parts:
        if "plate" not in o:
            continue
        w, h = o["plate"]
        front = math.cos(o.rotation_euler.z) > 0
        e = bpy.data.objects.new("PlateAnchor_%s_%dx%d" % ("F" if front else "R", round(w * 1000), round(h * 1000)), None)
        e.empty_display_size = 0.05
        e.location = o.location + Vector((0, 0.0075 if front else -0.0075, 0))
        collection.objects.link(e)
        e.parent = root


def door_handle(name, collection, mats, paint):
    bm = bmesh.new()
    add_box(bm, Vector((0, 0, 0)), (0.004, 0.16, 0.04), 1)
    add_box(bm, Vector((0.012, 0, 0)), (0.018, 0.13, 0.026), 0)
    obj = new_object(name, bm, collection, [paint, mats["trim"]])
    bevel(obj, 0.006, 3)
    return obj


def exhaust_tip(name, collection, mats, r=0.03, length=0.12):
    bm = bmesh.new()
    revolve(bm, [(-length, r - 0.003), (0, r - 0.003), (0.005, r), (-length, r)], 32)
    obj = new_object(name, bm, collection, [mats["exhaust"]])
    obj.rotation_euler.z = -math.pi / 2                  # the open end to the rear
    smooth(obj, 30)
    return obj


def exhaust(name, collection, mats, at, r, bottom, length=0.12, run=0.45):
    """A tail pipe that belongs to the car: the tip at `at` (its open end, facing -Y), a pipe forward from
    it (with a collar over the joint) that bends up into the underbody, and a hanger. bottom(x, y): height of the underbody there.
    Returns the parts."""
    x, y, z = at
    tip = exhaust_tip(name, collection, mats, r, length)
    tip.location = (x, y, z)
    out = [tip]
    y1 = y + length + run
    up = bottom(x, y1)
    up = (up if up is not None else z + 0.1) + 0.04

    def tube(tag, a, b, rad, mat):
        a, b = Vector(a), Vector(b)
        d = b - a
        bpy.ops.mesh.primitive_cylinder_add(vertices=20, radius=rad, depth=d.length, location=(a + b) / 2,
                                            rotation=d.to_track_quat("Z", "Y").to_euler())
        o = bpy.context.object
        o.name = name + tag
        o.data.materials.append(mat)
        for c in list(o.users_collection):
            c.objects.unlink(o)
        collection.objects.link(o)
        smooth(o, 30)
        out.append(o)

    tube("Pipe", (x, y + length * 0.5, z), (x, y1, z), r * 0.8, mats["exhaust"])
    tube("Collar", (x, y + length - 0.012, z), (x, y + length + 0.012, z), r * 1.15, mats["exhaust"])
    tube("Bend", (x, y1 - r * 0.5, z), (x, y1 + 0.14, max(up, z + 0.02)), r * 0.8, mats["exhaust"])
    yh = y + length + 0.06
    top = bottom(x, yh)
    if top is not None and top > z:
        tube("Hanger", (x, yh, z), (x, yh, top + 0.02), 0.007, mats["trim"])
    return out


def wiper(name, collection, mats, length=0.5):
    bm = bmesh.new()
    add_box(bm, Vector((length / 2, 0, 0)), (length, 0.012, 0.012), 0)
    add_box(bm, Vector((length * 0.55, 0, -0.01)), (length * 0.9, 0.006, 0.014), 0)
    obj = new_object(name, bm, collection, [mats["trim"]])
    return obj
