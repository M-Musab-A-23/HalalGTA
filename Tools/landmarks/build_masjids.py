"""The neighbourhood masjids: ten modest models in three styles, each built to its own footprint.

Footprints, place and gate side come from Assets/Art/Landmarks/Masjids/masjids.json (fitted to OpenStreetMap
outlines; where OpenStreetMap has only a point, to the free ground there). Each has a prayer hall with a
dome, one minaret, a walled courtyard, and a gate with its name (Tools/signs/masjid_signs.py).
Styles: A one dome and a square minaret; B a large and two small domes, round minaret; C a flat modern
hall with a low dome and a slender minaret.
Blender X = east, Y = north; the origin is on the ground in the middle of the plot.

Run:  blender -b --python Tools/landmarks/build_masjids.py
"""
import json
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

SKIRT = 3.0          # foundations below the floor, for sloping plots
FLOOR = 0.15
WALL, SHADE, PAVING, GLASS, GOLD, DOME, SIGN, CARPET = range(8)
OUT = os.path.join(ROOT, "Assets", "Art", "Landmarks", "Masjids")


class Build:
    def __init__(self):
        self.bm = bmesh.new()
        self.uv = self.bm.loops.layers.uv.new("UVMap")

    def box(self, x0, x1, y0, y1, z0, z1, mat):
        P.add_box(self.bm, Vector(((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2)), (abs(x1 - x0), abs(y1 - y0), abs(z1 - z0)), mat)

    def quad(self, pts, mat):
        f = self.bm.faces.new([self.bm.verts.new(p) for p in pts])
        f.material_index = mat
        return f

    def lathe(self, x, y, profile, mat, steps=20):
        """Spins (radius, height) pairs round a vertical axis. The outside faces outwards."""
        rings = []
        for r, z in profile:
            if r < 1e-4:
                rings.append([self.bm.verts.new((x, y, z))])
            else:
                rings.append([self.bm.verts.new((x + r * math.cos(k * math.tau / steps), y + r * math.sin(k * math.tau / steps), z)) for k in range(steps)])
        for a, b in zip(rings, rings[1:]):
            for k in range(steps):
                j = (k + 1) % steps
                if len(a) == 1 and len(b) == 1:
                    continue
                if len(a) == 1:
                    f = (a[0], b[j], b[k])
                elif len(b) == 1:
                    f = (a[k], a[j], b[0])
                else:
                    f = (a[k], a[j], b[j], b[k])
                nf = self.bm.faces.new(f)
                nf.material_index, nf.smooth = mat, True

    def dome(self, x, y, z, r, mat=DOME, drum=0.7, lift=1.12):
        """A slightly pointed dome on a drum, with a finial and a crescent."""
        self.lathe(x, y, [(r * 1.06, z), (r * 1.06, z + drum), (r * 1.12, z + drum + 0.1), (r * 1.0, z + drum + 0.22)], WALL)
        prof = []
        n = 9
        for i in range(n + 1):
            a = i / n * math.pi / 2
            prof.append((r * math.cos(a) * (1 + 0.06 * math.sin(2 * a)) if i < n else 0.0, z + drum + 0.2 + r * lift * math.sin(a) ** 0.92))
        self.lathe(x, y, prof, mat, 24)
        top = prof[-1][1]
        self.finial(x, y, top - 0.05, max(0.5, r * 0.32))

    def finial(self, x, y, z, h):
        self.lathe(x, y, [(h * 0.07, z), (h * 0.07, z + h * 0.3), (h * 0.18, z + h * 0.45), (h * 0.05, z + h * 0.6), (h * 0.04, z + h)], GOLD, 8)
        # the crescent, open upwards
        r, c, n = h * 0.34, z + h * 1.3, 14
        outer = [(r * math.cos(a), r * math.sin(a)) for a in (math.radians(125 + 290 * i / n) for i in range(n + 1))]
        inner = []
        for i in range(n + 1):
            t = abs(i / n - 0.5) * 2
            a = math.radians(125 + 290 * i / n)
            k = 0.70 + 0.30 * t ** 3
            inner.append((r * k * math.cos(a), r * k * math.sin(a) + r * 0.1 * (1 - t ** 3)))
        for side in (-1, 1):
            for i in range(n):
                pts = [outer[i], outer[i + 1], inner[i + 1], inner[i]]
                pts = pts if side < 0 else pts[::-1]
                self.quad([(x + px, y + side * 0.03, c + pz) for px, pz in pts], GOLD)

    def arch(self, x, y, z, w, h, depth, mat, face=-1, n=8):
        """A pointed arch panel (window or doorway) in the plane y, looking along face * Y."""
        half = w / 2
        spring = h * 0.62
        pts = [(-half, 0), (half, 0), (half, spring)]
        for i in range(1, n):
            t = i / n
            pts.append((half * (1 - t) ** 0.62 if t < 1 else 0, spring + (h - spring) * t ** 0.85))
        pts.append((0, h))
        for i in range(n - 1, 0, -1):
            t = i / n
            pts.append((-half * (1 - t) ** 0.62, spring + (h - spring) * t ** 0.85))
        pts.append((-half, spring))
        ring = [(x + px, y + face * depth, z + pz) for px, pz in pts]
        self.quad(ring if face < 0 else ring[::-1], mat)
        return pts

    def side_arch(self, x, y, z, w, h, depth, mat, face):
        """The same on a wall that looks along face * X."""
        before = set(self.bm.faces)
        self.arch(0, 0, 0, w, h, 0, mat, -1)
        new = [f for f in self.bm.faces if f not in before]
        vs = {v for f in new for v in f.verts}
        turn = Matrix.Rotation(math.pi / 2 * face, 4, "Z")
        bmesh.ops.transform(self.bm, matrix=Matrix.Translation((x + face * depth, y, z)) @ turn, verts=list(vs))

    def merlons(self, x0, x1, y0, y1, z, step=0.9, h=0.38):
        """A row of small pointed battlements along the edges of a roof."""
        def row(a, b, along_x, fixed, out):
            n = max(2, int(abs(b - a) / step))
            for i in range(n):
                c = a + (b - a) * (i + 0.5) / n
                w = abs(b - a) / n * 0.34
                p = [(c - w, z), (c + w, z), (c + w, z + h * 0.6), (c, z + h), (c - w, z + h * 0.6)]
                for s in (-1, 1):
                    q = [((u, fixed + s * 0.06, v) if along_x else (fixed + s * 0.06, u, v)) for u, v in p]
                    self.quad(q if (s < 0) == along_x else q[::-1], WALL)
        row(x0, x1, True, y0, -1)
        row(x0, x1, True, y1, 1)
        row(y0, y1, False, x0, -1)
        row(y0, y1, False, x1, 1)

    def minaret(self, x, y, h, r, style):
        if style == "A":                                       # square shaft, open square lantern
            self.box(x - r * 1.25, x + r * 1.25, y - r * 1.25, y + r * 1.25, -SKIRT, 2.2, WALL)
            self.box(x - r, x + r, y - r, y + r, 2.2, h * 0.74, WALL)
            for k in range(1, 4):
                zz = 2.2 + (h * 0.74 - 2.2) * k / 4
                self.box(x - r - 0.05, x + r + 0.05, y - r - 0.05, y + r + 0.05, zz, zz + 0.16, SHADE)
            z = h * 0.74
            self.box(x - r * 1.55, x + r * 1.55, y - r * 1.55, y + r * 1.55, z, z + 0.3, SHADE)
            self.box(x - r * 1.5, x + r * 1.5, y - r * 1.5, y - r * 1.42, z + 0.3, z + 1.1, WALL)
            self.box(x - r * 1.5, x + r * 1.5, y + r * 1.42, y + r * 1.5, z + 0.3, z + 1.1, WALL)
            self.box(x - r * 1.5, x - r * 1.42, y - r * 1.5, y + r * 1.5, z + 0.3, z + 1.1, WALL)
            self.box(x + r * 1.42, x + r * 1.5, y - r * 1.5, y + r * 1.5, z + 0.3, z + 1.1, WALL)
            for sx in (-1, 1):
                for sy in (-1, 1):
                    self.box(x + sx * r * 0.8 - 0.12, x + sx * r * 0.8 + 0.12, y + sy * r * 0.8 - 0.12, y + sy * r * 0.8 + 0.12, z + 0.3, z + 2.6, WALL)
            self.box(x - r * 1.05, x + r * 1.05, y - r * 1.05, y + r * 1.05, z + 2.6, z + 2.85, SHADE)
            self.dome(x, y, z + 2.85, r * 0.8, drum=0.15)
            return
        thin = 0.72 if style == "C" else 1.0
        r *= thin
        steps = 8 if style == "C" else 16
        z1, z2 = h * 0.52, h * 0.80
        self.lathe(x, y, [(r * 1.5, -SKIRT), (r * 1.5, 1.6), (r * 1.15, 2.0), (r, z1), (r * 1.7, z1 + 0.35), (r * 1.7, z1 + 1.25), (r * 1.6, z1 + 1.25), (r * 1.6, z1 + 0.4),
                          (r * 0.86, z1 + 0.4), (r * 0.78, z2), (r * 1.45, z2 + 0.3), (r * 1.45, z2 + 1.15), (r * 1.35, z2 + 1.15), (r * 1.35, z2 + 0.35), (r * 0.62, z2 + 0.35),
                          (r * 0.6, h - r * 0.4)], WALL, steps)
        if style == "C":
            self.lathe(x, y, [(r * 0.75, h - r * 0.4), (r * 0.6, h), (0.0, h + r * 4.0)], DOME, steps)
            self.finial(x, y, h + r * 3.8, 0.7)
        else:
            self.dome(x, y, h - r * 0.4, r * 0.62, drum=0.1, lift=1.35)


def masjid(spec, index):
    b = Build()
    w, d, style = float(spec["width"]), float(spec["depth"]), spec["style"]
    x0, x1, y0, y1 = -w / 2, w / 2, -d / 2, d / 2                      # the gate is on the y0 side
    court = min(max(6.0, d * 0.42), 17.0)                               # depth of the courtyard
    hy0 = y0 + court
    hh = {"A": 5.2, "B": 6.2, "C": 5.6}[style] + min(1.4, w * 0.03)     # height of the hall
    t = 0.24
    # floor and foundations
    b.box(x0, x1, y0, y1, -SKIRT, FLOOR, PAVING)
    # ------------------------------------------------ prayer hall
    b.box(x0 + 0.3, x1 - 0.3, hy0, y1 - 0.3, FLOOR, hh, WALL)
    b.box(x0 + 0.1, x1 - 0.1, hy0 - 0.2, y1 - 0.1, hh, hh + 0.28, SHADE)
    b.box(x0 + 0.24, x1 - 0.24, hy0 - 0.06, y1 - 0.24, FLOOR, FLOOR + 0.55, SHADE)
    if style != "C":
        b.merlons(x0 + 0.16, x1 - 0.16, hy0 - 0.14, y1 - 0.16, hh + 0.28)
    else:
        b.box(x0 + 0.1, x1 - 0.1, hy0 - 0.2, hy0 - 0.02, hh + 0.28, hh + 0.95, WALL)
        b.box(x0 + 0.1, x1 - 0.1, y1 - 0.28, y1 - 0.1, hh + 0.28, hh + 0.95, WALL)
        b.box(x0 + 0.1, x0 + 0.28, hy0 - 0.2, y1 - 0.1, hh + 0.28, hh + 0.95, WALL)
        b.box(x1 - 0.28, x1 - 0.1, hy0 - 0.2, y1 - 0.1, hh + 0.28, hh + 0.95, WALL)
    # the front: a raised middle with the doorway, arched windows either side
    pw = min(w * 0.30, 7.5)
    b.box(-pw / 2, pw / 2, hy0 - 0.75, hy0 + 0.3, FLOOR, hh + 1.5, WALL)
    b.box(-pw / 2 - 0.12, pw / 2 + 0.12, hy0 - 0.87, hy0 + 0.35, hh + 1.5, hh + 1.75, SHADE)
    b.arch(0, hy0 - 0.75, FLOOR, pw * 0.74, hh + 0.3, 0.012, SHADE)
    b.arch(0, hy0 - 0.75, FLOOR, pw * 0.60, hh - 0.6, 0.024, GLASS)
    b.arch(0, hy0 - 0.75, FLOOR, min(1.7, pw * 0.34), 2.7, 0.036, GOLD)
    b.arch(0, hy0 - 0.75, FLOOR, min(1.5, pw * 0.30), 2.55, 0.048, CARPET)
    side = (w - 0.6 - pw) / 2
    n = max(1, int(side / 2.9))
    for s in (-1, 1):
        for i in range(n):
            cx = s * (pw / 2 + side * (i + 0.5) / n)
            ww = min(1.5, side / n * 0.55)
            b.arch(cx, hy0, FLOOR + 0.8, ww + 0.36, hh - 1.7, 0.012, SHADE)
            b.arch(cx, hy0, FLOOR + 0.95, ww, hh - 2.05, 0.024, GLASS)
    depth_h = y1 - 0.3 - hy0
    m = max(1, int(depth_h / 3.2))
    for s in (-1, 1):
        for i in range(m):
            cy = hy0 + depth_h * (i + 0.5) / m
            b.side_arch(s * (w / 2 - 0.3), cy, FLOOR + 0.95, 1.55, hh - 1.9, 0.012, SHADE, s)
            b.side_arch(s * (w / 2 - 0.3), cy, FLOOR + 1.05, 1.2, hh - 2.2, 0.024, GLASS, s)
    # domes
    cy = (hy0 + y1) / 2
    r = min(w * 0.17, depth_h * 0.36, 5.2)
    if style == "A":
        b.dome(0, cy, hh + 0.28, r)
    elif style == "B":
        b.dome(0, cy, hh + 0.28, r, drum=1.1)
        off = min(w * 0.32, r * 2.3)
        for s in (-1, 1):
            b.dome(s * off, cy, hh + 0.28, r * 0.52, drum=0.5)
    else:
        b.dome(0, cy, hh + 0.28, r * 1.1, mat=WALL, drum=0.35, lift=0.72)
    # ------------------------------------------------ courtyard: wall, gate, minaret in the front corner
    gate = 3.2
    wall_h = 1.5
    for s in (-1, 1):
        b.box(s * (w / 2 - t), s * w / 2, y0, hy0, FLOOR, wall_h, WALL)
        b.box(s * (w / 2 - t - 0.06), s * (w / 2 + 0.06), y0 - 0.06, hy0, wall_h, wall_h + 0.12, SHADE)
        b.box(s * (gate / 2 + 0.45), s * w / 2, y0, y0 + t, FLOOR, wall_h, WALL)
        b.box(s * (gate / 2 + 0.45), s * (w / 2 + 0.06), y0 - 0.06, y0 + t + 0.06, wall_h, wall_h + 0.12, SHADE)
        b.box(s * gate / 2, s * (gate / 2 + 0.6), y0 - 0.1, y0 + 0.5, -SKIRT, 3.5, WALL)
        b.box(s * (gate / 2 - 0.05), s * (gate / 2 + 0.68), y0 - 0.17, y0 + 0.57, 3.0, 3.14, SHADE)
    sw = 4.4                                                            # the board, 5 : 1
    b.box(-sw / 2 - 0.1, sw / 2 + 0.1, y0 - 0.05, y0 + 0.45, 3.3, 4.3, WALL)
    b.box(-sw / 2 - 0.2, sw / 2 + 0.2, y0 - 0.15, y0 + 0.55, 4.3, 4.48, SHADE)
    f = b.quad([(-sw / 2, y0 - 0.062, 3.36), (sw / 2, y0 - 0.062, 3.36), (sw / 2, y0 - 0.062, 4.24), (-sw / 2, y0 - 0.062, 4.24)], SIGN)
    u0, v1 = (index % 2) / 2.0, 1.0 - (index // 2) / 5.0
    for loop, (u, v) in zip(f.loops, ((0, 0), (1, 0), (1, 1), (0, 1))):
        loop[b.uv].uv = (u0 + u / 2.0, v1 - 0.2 + v * 0.2)
    b.lathe(0, y0 + 0.2, [(0.55, 4.48), (0.55, 4.62), (0.5, 4.8), (0.36, 5.02), (0.0, 5.2)], DOME, 14)
    # steps down to the street: the ground at the gate is lower than the floor on a sloping plot
    for k in range(7):
        b.box(-gate / 2 - 0.5, gate / 2 + 0.5, y0 - 0.32 * (k + 1), y0, -SKIRT, FLOOR - 0.15 * (k + 1), PAVING)
    # a carpet of darker paving marks the rows to pray in, and a small ablution bench
    b.box(x0 + 1.6, x1 - 1.6, y0 + 2.2, hy0 - 1.3, FLOOR, FLOOR + 0.02, SHADE)
    mr = 0.62 if w < 22 else 0.8
    mh = {"A": 15.0, "B": 18.0, "C": 17.0}[style] + min(5.0, w * 0.08)
    b.minaret(x1 - mr * 1.6, hy0 - mr * 1.7, mh, mr, style)
    b.box(x0 + 0.5, x0 + 0.95, y0 + 1.0, min(y0 + 4.6, hy0 - 1.0), FLOOR, FLOOR + 0.45, WALL)
    b.box(x0 + t, x0 + 0.34, y0 + 1.0, min(y0 + 4.6, hy0 - 1.0), FLOOR + 0.9, FLOOR + 1.05, GOLD)

    vkit_stage.clear_scene()
    col = bpy.data.collections.new("Masjid")
    bpy.context.scene.collection.children.link(col)
    mats = [M.simple("Landmark masjid wall", (0.82, 0.80, 0.74), 0.0, 0.6), M.simple("Landmark marble shade", (0.58, 0.57, 0.54), 0.0, 0.6),
            M.simple("Landmark courtyard paving", (0.66, 0.63, 0.57), 0.0, 0.7), M.simple("Landmark dark glazing", (0.035, 0.05, 0.06), 0.0, 0.15),
            M.simple("Landmark gold", (0.83, 0.60, 0.18), 1.0, 0.25), M.simple("Landmark masjid dome", (0.05, 0.30, 0.17), 0.0, 0.35),
            M.simple("Landmark masjid sign", (0.05, 0.29, 0.17), 0.0, 0.5), M.simple("Landmark masjid door", (0.20, 0.11, 0.05), 0.0, 0.5)]
    ob = P.new_object("Masjid_" + spec["id"], b.bm, col, mats)
    ob.data.set_sharp_from_angle(angle=math.radians(40))
    # Z turn that brings the gate side (-Y) to look the way of spec["yaw"] (from north, clockwise)
    ob.data.transform(Matrix.Rotation(math.pi - math.radians(spec["yaw"]), 4, "Z"))
    ob.data.calc_loop_triangles()
    tris = len(ob.data.loop_triangles)
    os.makedirs(OUT, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, ob.name + ".fbx"), use_selection=True, object_types={"MESH"}, axis_forward="Z", axis_up="Y",
                             apply_unit_scale=True, bake_space_transform=True, mesh_smooth_type="FACE", add_leaf_bones=False, bake_anim=False)
    sys.stdout.write("MASJID %s style %s %.0f x %.0f m, %d triangles\n" % (ob.name, style, w, d, tris))
    return ob, max(w, d)


def preview(ob, size, spec):
    vkit_stage.studio(target=(0, 0, 4), distance=size * 1.5, height=size * 0.45, azimuth=35)
    bpy.data.objects["_StudioGround"].scale = (30, 30, 1)
    sun = bpy.data.lights.new("_Sun", "SUN")
    sun.energy, sun.angle = 2.6, 0.02
    so = bpy.data.objects.new("_Sun", sun)
    so.rotation_euler = (math.radians(48), 0, math.radians(spec["yaw"] * -1 + 220))
    bpy.context.scene.collection.objects.link(so)
    cam = bpy.context.scene.camera
    a = math.radians(spec["yaw"] + 28)
    cam.location = Vector((math.sin(a) * size * 1.45, math.cos(a) * size * 1.45, size * 0.42 + 2))
    cam.rotation_euler = (Vector((0, 0, 4.5)) - cam.location).to_track_quat("-Z", "Y").to_euler()
    vkit_stage.render(os.path.join(ROOT, "Verification", "Landmarks", ob.name + ".png"))


with open(os.path.join(OUT, "masjids.json"), encoding="utf-8") as fh:
    SPECS = json.load(fh)["masjids"]
shown = set()
for i, s in enumerate(SPECS):
    o, span = masjid(s, i)
    if s["style"] not in shown:
        shown.add(s["style"])
        preview(o, span, s)
