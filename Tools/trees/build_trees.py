"""Margalla Drive trees and shrubs: the greenery of Islamabad's avenues and green belts.

    blender -b --python Tools/trees/build_trees.py

Five kinds, each exported as one FBX with two meshes, <Kind>_LOD0 (trunk, branches and leaf clumps,
a few thousand triangles) and <Kind>_LOD1 (a few hundred, for the distance). Unity draws them by
instancing (Assets/Scripts/Map/Greenery.cs), so the materials are only placeholders: the trunk is
material 0 ("Bark"), the foliage material 1 ("Leaves"); vertex colours carry the light and dark of
the canopy and, in red, how far a vertex is from the trunk base (for the wind sway).

    Sheesham   broad irregular canopy, the common avenue tree
    ChirPine   tall, layered, the Margalla pine
    Safeda     eucalyptus: pale trunk, high sparse crown
    Amaltas    medium, rounded, golden flower sprays
    Shrub      clipped verge bush

Writes Assets/Art/Trees/<Kind>.fbx, Blender/Trees/Trees.blend, Verification/Trees/trees.png.
"""
import math
import os
import random
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector, noise

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, os.path.join(REPO, "Tools", "vehicles"))
import vkit_materials as M  # noqa: E402
import vkit_stage as S  # noqa: E402

TAU = 2 * math.pi


class Builder:
    """Accumulates geometry in one bmesh with a colour layer: (shade, unused, unused, sway)."""

    def __init__(self, height):
        self.bm = bmesh.new()
        self.col = self.bm.loops.layers.color.new("Col")
        self.height = height

    def _paint(self, faces, shade, mi):
        for f in faces:
            f.material_index = mi
            for l in f.loops:
                z = l.vert.co.z
                sway = max(0.0, min(1.0, z / self.height)) ** 1.5
                if mi == 0:
                    sway *= 0.3
                l[self.col] = (shade, shade, shade, sway)

    def branch(self, a, b, ra, rb, seg=7, shade=1.0):
        a, b = Vector(a), Vector(b)
        d = (b - a).normalized()
        u = d.orthogonal().normalized()
        v = d.cross(u)
        rings = []
        for p, r in ((a, ra), (b, rb)):
            rings.append([self.bm.verts.new(p + r * (math.cos(TAU * k / seg) * u + math.sin(TAU * k / seg) * v))
                          for k in range(seg)])
        faces = [self.bm.faces.new((rings[0][k], rings[0][(k + 1) % seg], rings[1][(k + 1) % seg], rings[1][k]))
                 for k in range(seg)]
        tip = self.bm.verts.new(b + d * rb)
        faces += [self.bm.faces.new((rings[1][k], rings[1][(k + 1) % seg], tip)) for k in range(seg)]
        self._paint(faces, shade, 0)

    def clump(self, c, r, sub=1, rough=0.35, squash=0.8, seed=0, shade=1.0, mi=1):
        """A leaf clump: an icosphere with its surface pushed in and out by noise (reads as leaves)."""
        res = bmesh.ops.create_icosphere(self.bm, subdivisions=sub, radius=1.0)
        off = Vector((seed * 1.7, seed * 3.1, seed * 0.7))
        for vt in res["verts"]:
            d = vt.co.normalized()
            n = noise.noise(d * 2.2 + off) * 0.6 + noise.noise(d * 5.0 + off) * 0.4
            k = 1.0 + rough * n
            vt.co = Vector(c) + Vector((d.x * r * k, d.y * r * k, d.z * r * squash * k))
        faces = list({f for vt in res["verts"] for f in vt.link_faces})
        for f in faces:
            f.material_index = mi
            for l in f.loops:
                p = l.vert.co
                # lighter on top and outside, darker underneath: cheap canopy self-shadow
                up = (p.z - c[2]) / max(0.01, r)
                sh = shade * (0.78 + 0.22 * max(-1.0, min(1.0, up)))
                sway = max(0.0, min(1.0, p.z / self.height)) ** 1.5
                l[self.col] = (sh, sh, sh, sway)

    def cone(self, c, r, h, seg=10, shade=1.0, droop=0.25, seed=0):
        """A drooping layered whorl of pine needles."""
        rnd = random.Random(seed)
        top = self.bm.verts.new(Vector(c) + Vector((0, 0, h)))
        ring = []
        for k in range(seg):
            t = TAU * k / seg + rnd.uniform(-0.1, 0.1)
            rr = r * rnd.uniform(0.8, 1.15)
            ring.append(self.bm.verts.new(Vector(c) + Vector((rr * math.cos(t), rr * math.sin(t), -droop * h * rnd.uniform(0.6, 1.3)))))
        inner = self.bm.verts.new(Vector(c) + Vector((0, 0, h * 0.15)))
        faces = [self.bm.faces.new((ring[k], ring[(k + 1) % seg], top)) for k in range(seg)]
        faces += [self.bm.faces.new((ring[(k + 1) % seg], ring[k], inner)) for k in range(seg)]
        self._paint(faces, shade, 1)
        for f in faces:
            for l in f.loops:
                if l.vert is inner:
                    l[self.col] = (shade * 0.6, shade * 0.6, shade * 0.6, l[self.col][3])

    def to_object(self, name, mats, col):
        bmesh.ops.recalc_face_normals(self.bm, faces=self.bm.faces)
        me = bpy.data.meshes.new(name)
        self.bm.to_mesh(me)
        self.bm.free()
        for m in mats:
            me.materials.append(m)
        for p in me.polygons:
            p.use_smooth = True
        ob = bpy.data.objects.new(name, me)
        col.objects.link(ob)
        return ob


def trunk_path(rnd, h, lean=0.06, steps=5):
    pts = [Vector((0, 0, 0))]
    dx, dy = rnd.uniform(-lean, lean), rnd.uniform(-lean, lean)
    for i in range(1, steps + 1):
        z = h * i / steps
        pts.append(Vector((dx * z + rnd.uniform(-0.05, 0.05), dy * z + rnd.uniform(-0.05, 0.05), z)))
    return pts


def broadleaf(b, rnd, h, trunk_r, crown_r, crown_z, clumps, sub, shade, flowers=None):
    """Trunk that forks into 3-5 limbs, each ending in a cluster of leaf clumps."""
    pts = trunk_path(rnd, crown_z, steps=4)
    for i in range(len(pts) - 1):
        k0, k1 = i / (len(pts) - 1), (i + 1) / (len(pts) - 1)
        b.branch(pts[i], pts[i + 1], trunk_r * (1.15 - 0.4 * k0), trunk_r * (1.15 - 0.4 * k1), seg=9)
    fork = pts[-1]
    limbs = rnd.randint(4, 6)
    ends = []
    for i in range(limbs):
        t = TAU * i / limbs + rnd.uniform(-0.4, 0.4)
        out = crown_r * rnd.uniform(0.45, 0.75)
        end = fork + Vector((out * math.cos(t), out * math.sin(t), (h - crown_z) * rnd.uniform(0.35, 0.65)))
        b.branch(fork, end, trunk_r * 0.6, trunk_r * 0.25, seg=7)
        ends.append(end)
        # twigs off each limb
        for f in (0.45, 0.7):
            mid = fork.lerp(end, f)
            tw = mid + Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), 0.5)).normalized() * crown_r * rnd.uniform(0.3, 0.5)
            b.branch(mid, tw, trunk_r * 0.22, trunk_r * 0.08, seg=5)
            ends.append(tw)
    centre = Vector((fork.x, fork.y, crown_z + (h - crown_z) * 0.5))
    for i in range(clumps):
        if i < len(ends):
            c = ends[i] + Vector((0, 0, rnd.uniform(0.1, 0.6)))
        else:
            d = Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), rnd.uniform(-0.45, 0.8)))
            if d.length > 1:
                d.normalize()
            c = centre + Vector((d.x * crown_r * 0.75, d.y * crown_r * 0.75, d.z * (h - crown_z) * 0.42))
        inner = i >= len(ends) and i % 4 == 0
        r = crown_r * (rnd.uniform(0.34, 0.46) if inner else rnd.uniform(0.17, 0.28))
        b.clump(c, r, sub=sub if inner else 1, rough=0.32 if inner else 0.45, seed=rnd.random() * 50,
                shade=shade * rnd.uniform(0.82, 1.12) * (0.85 if inner else 1.0))
    if flowers:
        for i in range(flowers):
            d = Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), rnd.uniform(-0.6, 0.3))).normalized()
            c = centre + Vector((d.x * crown_r * 0.95, d.y * crown_r * 0.95, d.z * (h - crown_z) * 0.5))
            b.clump(c - Vector((0, 0, 0.25)), crown_r * 0.07, sub=1, rough=0.3, squash=2.6, seed=i, shade=1.0, mi=2)   # hanging golden sprays


def low_broadleaf(b, rnd, h, trunk_r, crown_r, crown_z, shade):
    b.branch((0, 0, 0), (0, 0, crown_z + (h - crown_z) * 0.3), trunk_r, trunk_r * 0.7, seg=5)
    centre = Vector((0, 0, crown_z + (h - crown_z) * 0.5))
    for i in range(3):
        t = TAU * i / 3
        c = centre + Vector((crown_r * 0.35 * math.cos(t), crown_r * 0.35 * math.sin(t), rnd.uniform(-0.2, 0.4)))
        b.clump(c, crown_r * 0.62, sub=1, rough=0.25, seed=i, shade=shade)


def build(kind, col, mats):
    rnd = random.Random(sum(map(ord, kind)))          # fixed: str hash is salted per run
    out = []
    if kind == "Sheesham":
        h = 11.0
        b = Builder(h)
        broadleaf(b, rnd, h, 0.28, 4.2, 3.6, 52, 2, 1.0)
        out.append(b.to_object(kind + "_LOD0", mats, col))
        b = Builder(h)
        low_broadleaf(b, random.Random(1), h, 0.28, 4.2, 3.6, 1.0)
        out.append(b.to_object(kind + "_LOD1", mats, col))
    elif kind == "Amaltas":
        h = 8.0
        b = Builder(h)
        broadleaf(b, rnd, h, 0.22, 3.2, 2.6, 42, 2, 1.12, flowers=48)
        out.append(b.to_object(kind + "_LOD0", mats, col))
        b = Builder(h)
        low_broadleaf(b, random.Random(2), h, 0.22, 3.2, 2.6, 1.12)
        out.append(b.to_object(kind + "_LOD1", mats, col))
    elif kind == "Safeda":
        h = 20.0
        b = Builder(h)
        pts = trunk_path(rnd, h * 0.8, lean=0.03, steps=6)
        for i in range(len(pts) - 1):
            b.branch(pts[i], pts[i + 1], 0.3 * (1 - 0.6 * i / 6), 0.3 * (1 - 0.6 * (i + 1) / 6), seg=9, shade=1.0)
        top = pts[-1]
        for i in range(28):
            d = Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), rnd.uniform(-0.6, 1.0))).normalized()
            c = top + Vector((d.x * 2.8, d.y * 2.8, d.z * 3.8 - 1.2))
            if i % 3 == 0:
                b.branch(top - Vector((0, 0, 3.5 + rnd.uniform(0, 2))), c, 0.12, 0.04, seg=5)
            b.clump(c, rnd.uniform(0.8, 1.3), sub=1, rough=0.55, squash=1.2, seed=i, shade=rnd.uniform(0.85, 1.05))
        out.append(b.to_object(kind + "_LOD0", mats, col))
        b = Builder(h)
        b.branch((0, 0, 0), (0, 0, h * 0.8), 0.3, 0.12, seg=5)
        for i in range(3):
            t = TAU * i / 3
            b.clump(Vector((1.2 * math.cos(t), 1.2 * math.sin(t), h * 0.8 + 0.5)), 2.4, sub=1, rough=0.3, squash=1.1, seed=i, shade=0.95)
        out.append(b.to_object(kind + "_LOD1", mats, col))
    elif kind == "ChirPine":
        h = 16.0
        b = Builder(h)
        pts = trunk_path(rnd, h * 0.95, lean=0.02, steps=6)
        for i in range(len(pts) - 1):
            b.branch(pts[i], pts[i + 1], 0.32 * (1 - 0.8 * i / 6), 0.32 * (1 - 0.8 * (i + 1) / 6), seg=8)
        layers = 9
        for i in range(layers):
            k = i / (layers - 1)
            z = h * (0.42 + 0.55 * k)
            r = 3.4 * (1.0 - 0.72 * k) + rnd.uniform(-0.2, 0.2)
            c = Vector((pts[-1].x * z / h, pts[-1].y * z / h, z))
            arms = 5 if k < 0.7 else 3
            for j in range(arms):
                t = TAU * j / arms + rnd.uniform(0, 0.8) + i
                mid = c + Vector((r * 0.5 * math.cos(t), r * 0.5 * math.sin(t), 0.25))
                tip = c + Vector((r * math.cos(t), r * math.sin(t), -0.35))
                b.branch(c, mid, 0.09 * (1 - 0.5 * k), 0.05, seg=4)
                b.branch(mid, tip, 0.05, 0.02, seg=4)
                for tuft in (mid, mid.lerp(tip, 0.6), tip):
                    b.clump(tuft + Vector((0, 0, 0.15)), r * 0.22 + 0.35, sub=1, rough=0.55, squash=0.55,
                            seed=i * 10 + j, shade=0.78 + 0.25 * k)
        b.cone(pts[-1] + Vector((0, 0, -0.6)), 0.9, 2.2, seg=10, shade=1.0, seed=99)
        out.append(b.to_object(kind + "_LOD0", mats, col))
        b = Builder(h)
        b.branch((0, 0, 0), (0, 0, h), 0.32, 0.06, seg=5)
        for i in range(3):
            k = i / 2
            b.cone(Vector((0, 0, h * (0.4 + 0.5 * k))), 3.0 * (1 - 0.65 * k), 2.6, seg=8, shade=0.85 + 0.15 * k, seed=i)
        out.append(b.to_object(kind + "_LOD1", mats, col))
    elif kind == "Shrub":
        h = 1.4
        b = Builder(h)
        for i in range(7):
            t = TAU * i / 7
            c = Vector((0.55 * math.cos(t), 0.55 * math.sin(t), 0.55 + rnd.uniform(-0.1, 0.2)))
            b.clump(c, 0.55, sub=2, rough=0.3, squash=0.9, seed=i, shade=rnd.uniform(0.85, 1.05))
        b.clump(Vector((0, 0, 0.85)), 0.6, sub=2, rough=0.3, seed=9, shade=1.0)
        out.append(b.to_object(kind + "_LOD0", mats, col))
        b = Builder(h)
        b.clump(Vector((0, 0, 0.65)), 0.95, sub=1, rough=0.2, squash=0.75, seed=1, shade=0.95)
        out.append(b.to_object(kind + "_LOD1", mats, col))
    return out


KINDS = {
    "Sheesham": ((0.24, 0.19, 0.15), (0.20, 0.33, 0.12)),
    "Amaltas": ((0.30, 0.25, 0.20), (0.27, 0.38, 0.13)),
    "Safeda": ((0.78, 0.74, 0.66), (0.33, 0.40, 0.27)),
    "ChirPine": ((0.27, 0.20, 0.15), (0.14, 0.26, 0.13)),
    "Shrub": ((0.20, 0.16, 0.12), (0.17, 0.30, 0.11)),
}


def main():
    S.clear_scene()
    flower = M.simple("Flowers", (0.95, 0.75, 0.08), roughness=0.6)
    report = []
    objs = {}
    for kind, (bark_c, leaf_c) in KINDS.items():
        col = bpy.data.collections.new(kind)
        bpy.context.scene.collection.children.link(col)
        mats = [M.simple("Bark " + kind, bark_c, roughness=0.9), M.simple("Leaves " + kind, leaf_c, roughness=0.8), flower]
        obs = build(kind, col, mats)
        objs[kind] = (col, obs)
        tris = ["%s %d" % (o.name, sum(len(p.vertices) - 2 for p in o.data.polygons)) for o in obs]
        h = max((o.matrix_world @ Vector(c)).z for o in obs for c in o.bound_box)
        report.append("%-9s height %5.1f m  %s" % (kind, h, "  ".join(tris)))
        S.export_fbx(col, os.path.join(REPO, "Assets", "Art", "Trees", kind + ".fbx"))

    # line-up render: LOD0 in front, LOD1 behind
    x = -14.0
    for kind, (col, obs) in objs.items():
        for o in obs:
            o.location = (x, 0 if o.name.endswith("LOD0") else 9.0, 0)
        x += 7.0
    S.studio(target=(0, 3, 7), distance=52, height=9, azimuth=200)
    for o in bpy.data.objects:
        if o.name == "_StudioGround":
            o.scale = (4, 4, 1)
    out = os.path.join(REPO, "Verification", "Trees")
    S.render(os.path.join(out, "trees.png"))
    blend = os.path.join(REPO, "Blender", "Trees", "Trees.blend")
    os.makedirs(os.path.dirname(blend), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=blend, copy=True)
    with open(os.path.join(out, "TreeBuild.txt"), "w") as fh:
        fh.write("\n".join(report) + "\n")
    sys.stdout.write("TREES\n" + "\n".join(report) + "\n")
    sys.stdout.flush()


main()
