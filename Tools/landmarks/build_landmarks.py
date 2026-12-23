"""Islamabad landmarks: Faisal Masjid and the Pakistan Monument.

Exterior models only, simplified. Positions, footprint size and orientation come from OpenStreetMap
(minaret and petal outlines); heights from published figures:
- Faisal Masjid: eight-faceted concrete shell on four girders, 40 m; minarets 90 m (sources give 79-90 m).
- Pakistan Monument: four large and three small granite petals round a star platform in water, 18 m.
Blender X = east, Y = north, like the map chunks; origin at ground level in the middle.

Run:  blender -b --python Tools/landmarks/build_landmarks.py
"""
import math
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "Tools", "vehicles"))
import vkit_materials as M  # noqa: E402
import vkit_parts as P  # noqa: E402
import vkit_stage  # noqa: E402

SKIRT = 8.0          # foundations reach this far below ground level, for sloping sites


def new(name, bm, col, mats, smooth=None):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    o = P.new_object(name, bm, col, mats)
    if smooth:
        P.smooth(o, smooth)
    return o


def prism(bm, pts, z0, z1, mat=0):
    lo = [bm.verts.new((x, y, z0)) for x, y in pts]
    hi = [bm.verts.new((x, y, z1)) for x, y in pts]
    faces = [bm.faces.new(hi), bm.faces.new(lo[::-1])]
    for i in range(len(pts)):
        j = (i + 1) % len(pts)
        faces.append(bm.faces.new((lo[i], lo[j], hi[j], hi[i])))
    for f in faces:
        f.material_index = mat


def bar(bm, a, b, w, mat=0):
    a, b = Vector(a), Vector(b)
    vs = P.add_box(bm, Vector((0, 0, 0)), (w, w, (b - a).length), mat)
    bmesh.ops.transform(bm, matrix=Matrix.Translation((a + b) / 2) @ (b - a).to_track_quat("Z", "Y").to_matrix().to_4x4(), verts=vs)


def crescent(bm, at, r, mat=0, thick=0.12):
    """Upright crescent, horns up, standing on `at`."""
    n = 20
    ring = []
    for i in range(n + 1):                                  # outer arc, then back along the inner one
        a = math.radians(125 + 290 * i / n)
        ring.append((r * math.cos(a), r * math.sin(a)))
    ring = [(x, z) for x, z in ring]
    inner = []
    for i in range(n + 1):
        a = math.radians(125 + 290 * (n - i) / n)
        t = abs(i / n - 0.5) * 2
        k = 0.72 + 0.28 * t ** 3
        inner.append((r * k * math.cos(a), r * k * math.sin(a) + r * 0.10 * (1 - t ** 3)))
    c = Vector(at) + Vector((0, 0, r))
    for side in (-1, 1):
        o = [bm.verts.new(c + Vector((x, side * thick, z))) for x, z in ring]
        q = [bm.verts.new(c + Vector((x, side * thick, z))) for x, z in reversed(inner)]
        for i in range(n):
            bm.faces.new((o[i], o[i + 1], q[i + 1], q[i])).material_index = mat
        if side < 0:
            back = (o, q)
    for k, front in enumerate((o, q)):
        for i in range(n):
            bm.faces.new((back[k][i], back[k][i + 1], front[i + 1], front[i])).material_index = mat


def finish(name, col, turn_deg):
    """Join everything into one mesh turned to its real-world bearing, export, render."""
    objs = [o for o in col.objects if o.type == "MESH"]
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        bpy.context.view_layer.objects.active = o
        o.select_set(True)
        for m in list(o.modifiers):
            bpy.ops.object.modifier_apply(modifier=m.name)
    bpy.ops.object.join()
    ob = bpy.context.object
    ob.name = ob.data.name = name
    ob.data.transform(Matrix.Rotation(math.radians(turn_deg), 4, "Z"))
    ob.data.calc_loop_triangles()
    tris = len(ob.data.loop_triangles)
    zs = [v.co.z for v in ob.data.vertices]
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(ROOT, "Blender", "Landmarks", name + ".blend"), copy=True)
    out = os.path.join(ROOT, "Assets", "Art", "Landmarks", name + ".fbx")
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.ops.export_scene.fbx(filepath=out, use_selection=True, object_types={"MESH"}, axis_forward="Z", axis_up="Y",
                             apply_unit_scale=True, bake_space_transform=True, mesh_smooth_type="FACE",
                             add_leaf_bones=False, bake_anim=False)
    sys.stdout.write("LANDMARK %s tris %d top %.1f m\n" % (name, tris, max(zs)))
    return ob


def shoot(name, target, dist, height, azimuth, tag):
    cam = bpy.context.scene.camera
    a = math.radians(azimuth)
    cam.location = Vector(target) + Vector((dist * math.sin(a), -dist * math.cos(a), height))
    cam.rotation_euler = (Vector(target) - cam.location).to_track_quat("-Z", "Y").to_euler()
    cam.data.clip_end = 2000
    vkit_stage.render(os.path.join(ROOT, "Verification", "Landmarks", "%s_%s.png" % (name, tag)))


def begin(name):
    vkit_stage.clear_scene()
    col = bpy.data.collections.new(name)
    bpy.context.scene.collection.children.link(col)
    return col


def stage(target, dist):
    vkit_stage.studio(target=target, distance=dist, height=dist * 0.2, azimuth=35)
    bpy.data.objects["_StudioGround"].scale = (60, 60, 1)
    bpy.data.objects["_StudioGround"].location.z = -0.05
    sun = bpy.data.lights.new("_Sun", "SUN")
    sun.energy, sun.angle = 2.6, 0.02
    so = bpy.data.objects.new("_Sun", sun)
    so.rotation_euler = (math.radians(48), 0, math.radians(35))
    bpy.context.scene.collection.objects.link(so)


for d in (("Blender", "Landmarks"), ("Assets", "Art", "Landmarks"), ("Verification", "Landmarks")):
    os.makedirs(os.path.join(ROOT, *d), exist_ok=True)


# ===================================================================== Faisal Masjid
def faisal():
    name = "FaisalMasjid"
    col = begin(name)
    marble = M.simple("Landmark white marble", (0.80, 0.79, 0.75), 0.0, 0.45)
    shade = M.simple("Landmark marble shade", (0.58, 0.57, 0.54), 0.0, 0.6)
    paving = M.simple("Landmark courtyard paving", (0.66, 0.63, 0.57), 0.0, 0.7)
    glass = M.simple("Landmark dark glazing", (0.035, 0.05, 0.06), 0.0, 0.15)
    gold = M.simple("Landmark gold", (0.83, 0.60, 0.18), 1.0, 0.25)
    water = M.simple("Landmark water", (0.05, 0.22, 0.27), 0.0, 0.08)
    mats = [marble, shade, paving, glass, gold, water]
    FLOOR = 1.6
    # platform, stepped edge, east courtyard with pool
    bm = bmesh.new()
    for k in range(4):
        h = 57.0 + 0.45 * (3 - k)
        prism(bm, [(-h, -h), (h, -h), (h, h), (-h, h)], -SKIRT if k == 0 else FLOOR * k / 4, FLOOR * (k + 1) / 4, 2 if k == 3 else 0)
    prism(bm, [(58.4, -46), (146, -46), (146, 46), (58.4, 46)], -SKIRT, 0.4, 2)
    ring = [(122 + 19 * math.cos(math.radians(22.5 + 45 * i)), 19 * math.sin(math.radians(22.5 + 45 * i))) for i in range(8)]
    pool = [(122 + 17.8 * math.cos(math.radians(22.5 + 45 * i)), 17.8 * math.sin(math.radians(22.5 + 45 * i))) for i in range(8)]
    prism(bm, ring, 0.4, 0.95, 0)
    prism(bm, pool, 0.90, 1.0, 5)
    new("Platform", bm, col, mats)
    # low arcade along both sides of the courtyard
    bm = bmesh.new()
    for sy in (-1, 1):
        for i in range(15):
            P.add_box(bm, Vector((61 + i * 6.0, sy * 43.5, 2.4)), (0.7, 0.7, 4.0), 0)
        P.add_box(bm, Vector((103, sy * 43.5, 4.75)), (86, 4.2, 0.7), 0)
    new("Arcade", bm, col, mats)
    # the shell: on each side two facets fold out along a central ridge that overhangs the glazing
    A, H, OUT, EAVE = 33.0, 40.0, 7.0, 15.0
    top = Vector((0, 0, FLOOR + H))
    for s in range(4):
        rot = Matrix.Rotation(math.pi / 2 * s, 3, "Z")
        p1, p2 = rot @ Vector((A, -A, FLOOR)), rot @ Vector((A, A, FLOOR))
        beak = rot @ Vector((A + OUT, 0, FLOOR + EAVE))
        bm = bmesh.new()
        t, a, b, m = (bm.verts.new(v) for v in (top, p1, p2, beak))
        bm.faces.new((t, a, m))
        bm.faces.new((t, m, b))
        for f in bm.faces:
            f.normal_update()
            if f.normal.dot(rot @ Vector((1, 0, 0.5))) < 0:
                f.normal_flip()
        o = P.new_object("Shell", bm, col, mats)
        solid = o.modifiers.new("Solid", "SOLIDIFY")
        solid.thickness, solid.offset, solid.use_even_offset = 1.1, -1.0, False
        # glazing set back under the eave, with vertical fins
        bm = bmesh.new()
        g1, g2 = rot @ Vector((A - 1.6, -A + 3.4, FLOOR)), rot @ Vector((A - 1.6, A - 3.4, FLOOR))
        g3 = rot @ Vector((A + OUT - 3.2, 0, FLOOR + EAVE - 1.6))
        f = bm.faces.new([bm.verts.new(v) for v in (g1, g2, g3)])
        f.material_index = 3
        f.normal_update()
        if f.normal.dot(rot @ Vector((1, 0, 0))) < 0:
            f.normal_flip()
        for i in range(1, 16):
            u = i / 16
            foot = g1.lerp(g2, u)
            k = 1 - abs(2 * u - 1)                          # height of the triangle above this foot
            apex_dir = g3 - (g1 + g2) / 2
            head = foot + apex_dir * k
            bar(bm, foot, head, 0.35, 1)
        for kk in (0.33, 0.66):
            mid = (g1 + g2) / 2 + (g3 - (g1 + g2) / 2) * kk
            half = (g2 - g1) / 2 * (1 - kk)
            bar(bm, mid - half, mid + half, 0.3, 1)
        P.new_object("Glazing", bm, col, mats)
        # girder along the hip
        bm = bmesh.new()
        bar(bm, p1 + Vector((0, 0, -0.4)), top + Vector((0, 0, 0.1)), 1.5, 1)
        new("Girder", bm, col, mats)
    bm = bmesh.new()
    bar(bm, top - Vector((0, 0, 0.5)), top + Vector((0, 0, 2.6)), 0.35, 4)
    crescent(bm, top + Vector((0, 0, 2.5)), 1.5, 4)
    new("RoofCrescent", bm, col, mats)
    # minarets at the corners of a 93.6 m square (OSM), pencil shaped, square with cut corners
    S = 46.8
    levels = [(5.1, -SKIRT), (5.1, 2.4), (2.3, 2.4), (2.2, 8), (1.85, 56), (1.85, 57), (2.6, 58.6), (2.6, 61.0),
              (1.75, 61.0), (1.6, 72), (0.14, 87.0)]
    for sx in (-1, 1):
        for sy in (-1, 1):
            bm = bmesh.new()
            rows = []
            for h, z in levels:
                c = h * 0.36
                pts = [(h, -c), (h, c), (c, h), (-c, h), (-h, c), (-h, -c), (-c, -h), (c, -h)]
                rows.append([bm.verts.new((sx * S + x, sy * S + y, z)) for x, y in pts])
            for j, (r0, r1) in enumerate(zip(rows, rows[1:])):
                for i in range(8):
                    f = bm.faces.new((r0[i], r0[(i + 1) % 8], r1[(i + 1) % 8], r1[i]))
                    f.material_index = 1 if i % 2 == 1 and 3 <= j <= 9 else 0      # shaded cut corners read as grooves
            bm.faces.new(rows[-1])
            new("Minaret", bm, col, mats)
            bm = bmesh.new()
            bar(bm, (sx * S, sy * S, 86.5), (sx * S, sy * S, 88.4), 0.22, 4)
            crescent(bm, (sx * S, sy * S, 88.2), 0.9, 4, 0.08)
            new("MinaretCrescent", bm, col, mats)
    finish(name, col, 13.6)
    stage((0, 0, 30), 230)
    shoot(name, (10, 0, 30), 230, 22, 60, "front")
    shoot(name, (20, 0, 22), 240, 150, 35, "above")


# ===================================================================== Pakistan Monument
def monument():
    name = "PakistanMonument"
    col = begin(name)
    granite = M.simple("Landmark pink granite", (0.46, 0.27, 0.22), 0.0, 0.4)
    mural = M.simple("Landmark carved stone", (0.60, 0.47, 0.37), 0.0, 0.75)
    paving = M.simple("Landmark plaza paving", (0.60, 0.57, 0.52), 0.0, 0.7)
    dark = M.simple("Landmark black granite", (0.03, 0.03, 0.035), 0.0, 0.2)
    gold = M.simple("Landmark gold", (0.83, 0.60, 0.18), 1.0, 0.25)
    water = M.simple("Landmark water", (0.05, 0.22, 0.27), 0.0, 0.08)
    mats = [granite, mural, paving, dark, gold, water]

    def disc(r, n=64):
        return [(r * math.cos(math.tau * i / n), r * math.sin(math.tau * i / n)) for i in range(n)]

    bm = bmesh.new()
    prism(bm, disc(34), -SKIRT, 0.15, 2)
    prism(bm, disc(30.5), 0.15, 0.30, 2)
    prism(bm, disc(27), 0.30, 0.45, 2)
    prism(bm, disc(10.6), 0.45, 0.80, 3)
    prism(bm, disc(10.1), 0.78, 0.84, 5)
    star = []
    for i in range(10):
        r = 7.6 if i % 2 == 0 else 7.6 * 0.42
        a = math.pi / 2 + math.pi * i / 5
        star.append((r * math.cos(a), r * math.sin(a)))
    prism(bm, star, 0.45, 1.15, 4)
    prism(bm, [(x * 0.93, y * 0.93) for x, y in star], 1.15, 1.22, 3)
    new("Plaza", bm, col, mats)

    def petal(angle, H, R, half_deg, lean):
        """Leaf-shaped curved shell standing on a circle of radius R, opening outward as it rises."""
        nu, nt = 20, 26
        bm = bmesh.new()
        grid = []
        for j in range(nt + 1):
            t = j / nt
            # leaf outline: widest at 45 % of the height, drawn to a point at the top
            w = (0.80 + 0.20 * math.sin(math.pi * min(1.0, t / 0.9))) * (1 - t ** 3.2) + 0.015
            r = R + lean * (t ** 1.6) - 1.2 * math.sin(math.pi * t)
            row = []
            for i in range(nu + 1):
                u = 2 * i / nu - 1
                a = math.radians(angle + u * half_deg * w)
                z = 0.4 + H * t - 0.10 * H * t * u * u * (1 - t)
                rr = r - 1.1 * (1 - u * u) * (1 - t)        # hollowed towards the plaza
                row.append(bm.verts.new((rr * math.cos(a), rr * math.sin(a), z)))
            grid.append(row)
        for j in range(nt):
            for i in range(nu):
                bm.faces.new((grid[j][i], grid[j][i + 1], grid[j + 1][i + 1], grid[j + 1][i]))
        out = Vector((math.cos(math.radians(angle)), math.sin(math.radians(angle)), 0))
        bm.normal_update()
        if sum((f.normal.dot(out) for f in bm.faces), 0.0) < 0:
            bmesh.ops.reverse_faces(bm, faces=bm.faces)
        o = P.new_object("Petal", bm, col, mats)
        solid = o.modifiers.new("Solid", "SOLIDIFY")
        solid.thickness, solid.offset, solid.material_offset = 0.7, -1.0, 1       # inner face = carved stone
        P.smooth(o, 40)

    for k in range(4):
        petal(45 + 90 * k, 17.6, 17.5, 33.0, 5.0)
    for k in range(3):
        petal(90 * k, 11.0, 13.4, 19.0, 2.6)
    # four low black walls between plaza and petals carry the gold inlay
    bm = bmesh.new()
    for k in range(4):
        rot = Matrix.Rotation(math.radians(45 + 90 * k), 3, "Z")
        vs = P.add_box(bm, Vector((0, 0, 0)), (0.5, 5.0, 1.3), 3)
        bmesh.ops.transform(bm, matrix=Matrix.Translation(rot @ Vector((12.6, 0, 1.05))) @ rot.to_4x4(), verts=vs)
        vs = P.add_box(bm, Vector((0, 0, 0)), (0.54, 5.0, 0.08), 4)
        bmesh.ops.transform(bm, matrix=Matrix.Translation(rot @ Vector((12.6, 0, 1.74))) @ rot.to_4x4(), verts=vs)
    new("Walls", bm, col, mats)
    finish(name, col, 0.0)
    stage((0, 0, 8), 62)
    shoot(name, (0, 0, 8), 70, 9, 0, "front")
    shoot(name, (0, 0, 6), 66, 44, 25, "above")


faisal()
monument()
