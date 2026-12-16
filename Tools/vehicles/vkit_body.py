"""Body shell construction: lofted superellipse sections, glazing, wheel arches,
panel gaps and level-of-detail meshes. Forward = +Y, up = +Z, metres."""
import math
import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


def _lerp(a, b, t):
    return a + (b - a) * t


def _sample(controls, step):
    """Densify control stations (sorted rear to front) with linear interpolation."""
    controls = sorted(controls, key=lambda c: c["y"])
    out = []
    for a, b in zip(controls, controls[1:]):
        n = max(1, int(math.ceil((b["y"] - a["y"]) / step)))
        for i in range(n):
            t = i / n
            out.append({k: _lerp(a[k], b[k], t) for k in a})
    out.append(dict(controls[-1]))
    return out


def _ring(st, n, exponent, taper):
    """Superellipse cross-section; x narrows toward the top by `taper`."""
    a = st["hw"]
    b = (st["zt"] - st["zb"]) / 2
    zc = (st["zb"] + st["zt"]) / 2
    pts = []
    for i in range(n):
        t = i / n * math.tau
        c, s = math.cos(t), math.sin(t)
        x = a * math.copysign(abs(c) ** (2 / exponent), c)
        z = zc + b * math.copysign(abs(s) ** (2 / exponent), s)
        h = (z - st["zb"]) / max(1e-6, st["zt"] - st["zb"])
        x *= 1 - st.get("taper", taper) * h
        pts.append((x, st["y"], z))
    return pts


def loft(name, collection, controls, materials, n=56, exponent=6.0, taper=0.0, step=0.025):
    stations = _sample(controls, step)
    bm = bmesh.new()
    rings = [[bm.verts.new(p) for p in _ring(s, n, exponent, taper)] for s in stations]
    for r0, r1 in zip(rings, rings[1:]):
        for i in range(n):
            j = (i + 1) % n
            bm.faces.new((r0[i], r0[j], r1[j], r1[i]))
    bm.faces.new(rings[0])
    bm.faces.new(list(reversed(rings[-1])))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for m in materials:
        me.materials.append(m)
    obj = bpy.data.objects.new(name, me)
    collection.objects.link(obj)
    for p in me.polygons:
        p.use_smooth = True
    me.set_sharp_from_angle(angle=math.radians(32))
    return obj


def assign(obj, rule):
    """rule(center: Vector, normal: Vector) -> material index or None."""
    for p in obj.data.polygons:
        idx = rule(p.center, p.normal)
        if idx is not None:
            p.material_index = idx


def cut_arches(body, axles, x_half, radius, zc, liner_mat, collection, min_z=0.2):
    """Boolean out wheel arches and add black arch liners. Returns liners."""
    cutters, liners = [], []
    for y in axles:
        bpy.ops.mesh.primitive_cylinder_add(vertices=64, radius=radius, depth=x_half * 2 + 0.6,
                                            location=(0, y, zc), rotation=(0, math.pi / 2, 0))
        cut = bpy.context.object
        cutters.append(cut)
        mod = body.modifiers.new("Arch", "BOOLEAN")
        mod.operation = "DIFFERENCE"
        mod.solver = "EXACT"
        mod.object = cut
        for side in (-1, 1):
            bm = bmesh.new()
            segs = 48
            ring_o, ring_i = [], []
            lo_a = math.asin(max(-1.0, min(1.0, (min_z - zc) / radius)))
            for i in range(segs + 1):
                a = lo_a + (math.pi - 2 * lo_a) * i / segs
                yy, zz = y + radius * math.cos(a), zc + radius * math.sin(a)
                ring_o.append(bm.verts.new((side * (x_half - 0.015), yy, zz)))
                ring_i.append(bm.verts.new((side * (x_half - 0.30), yy, zz)))
            for i in range(segs):
                bm.faces.new((ring_o[i], ring_o[i + 1], ring_i[i + 1], ring_i[i]))
            me = bpy.data.meshes.new("ArchLiner")
            bm.to_mesh(me)
            bm.free()
            me.materials.append(liner_mat)
            for p in me.polygons:
                p.use_smooth = True
            lo = bpy.data.objects.new("ArchLiner", me)
            collection.objects.link(lo)
            liners.append(lo)
    bpy.context.view_layer.objects.active = body
    for mod in [m for m in body.modifiers if m.type == "BOOLEAN"]:
        bpy.ops.object.modifier_apply(modifier=mod.name)
    for c in cutters:
        bpy.data.objects.remove(c, do_unlink=True)
    return liners


class Surface:
    """Ray-cast helper to place details flush on the body."""

    def __init__(self, obj):
        deps = bpy.context.evaluated_depsgraph_get()
        self.tree = BVHTree.FromObject(obj, deps)

    def side_x(self, y, z, side=1):
        hit = self.tree.ray_cast(Vector((side * 3, y, z)), Vector((-side, 0, 0)))
        return hit[0].x if hit[0] else None

    def top_z(self, x, y):
        hit = self.tree.ray_cast(Vector((x, y, 4)), Vector((0, 0, -1)))
        return hit[0].z if hit[0] else None

    def end_y(self, x, z, front=True):
        s = 1 if front else -1
        hit = self.tree.ray_cast(Vector((x, s * 4, z)), Vector((0, -s, 0)))
        return hit[0].y if hit[0] else None


def side_line(name, collection, mat, surf, pts, width=0.006, lift=0.0015):
    """Dark panel-gap strip following the body side through (y, z) points, both sides."""
    bm = bmesh.new()
    for side in (-1, 1):
        rows = []
        for (y, z) in pts:
            x = surf.side_x(y, z, side)
            if x is None:
                continue
            rows.append((Vector((x + side * lift, y, z))))
        prev = None
        for i in range(len(rows) - 1):
            a, b = rows[i], rows[i + 1]
            d = (b - a).normalized()
            off = Vector((0, -d.z, d.y)) * (width / 2)
            q = [bm.verts.new(a - off), bm.verts.new(a + off), bm.verts.new(b + off), bm.verts.new(b - off)]
            bm.faces.new(q if side > 0 else q[::-1])
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    me.materials.append(mat)
    obj = bpy.data.objects.new(name, me)
    collection.objects.link(obj)
    return obj


def top_line(name, collection, mat, surf, pts, width=0.006, lift=0.0015):
    """Dark shut-line strip draped over the top of the body through (x, y) points."""
    bm = bmesh.new()
    rows = []
    for (x, y) in pts:
        z = surf.top_z(x, y)
        if z is not None:
            rows.append(Vector((x, y, z + lift)))
    for a, b in zip(rows, rows[1:]):
        d = (b - a).normalized()
        off = Vector((-d.y, d.x, 0)).normalized() * (width / 2)
        bm.faces.new([bm.verts.new(a - off), bm.verts.new(a + off), bm.verts.new(b + off), bm.verts.new(b - off)])
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    me.materials.append(mat)
    obj = bpy.data.objects.new(name, me)
    collection.objects.link(obj)
    return obj


def bonnet_lines(collection, mat, surf, y_rear, y_front, half):
    """Bonnet (or boot lid) outline: rear edge across, plus both side edges."""
    n = 24
    across = [(-half + 2 * half * i / n, y_rear) for i in range(n + 1)]
    out = [top_line("ShutLine", collection, mat, surf, across)]
    for sx in (-1, 1):
        side = [(sx * half, y_rear + (y_front - y_rear) * i / n) for i in range(n + 1)]
        out.append(top_line("ShutLine", collection, mat, surf, side))
    return out


def make_lods(objects, parent, collection, ratios=(0.35, 0.1)):
    """Join `objects` into <parent>_LOD0 and create decimated LOD1/LOD2 siblings."""
    bpy.ops.object.select_all(action="DESELECT")
    for o in objects:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]
    for o in objects:
        bpy.context.view_layer.objects.active = o
        for m in list(o.modifiers):
            try:
                bpy.ops.object.modifier_apply(modifier=m.name)
            except RuntimeError:
                o.modifiers.remove(m)
    bpy.context.view_layer.objects.active = objects[0]
    bpy.ops.object.join()
    lod0 = bpy.context.object
    lod0.name = parent.name + "_Body_LOD0"
    lod0.parent = parent
    out = [lod0]
    for i, r in enumerate(ratios, start=1):
        lod = lod0.copy()
        lod.data = lod0.data.copy()
        lod.name = f"{parent.name}_Body_LOD{i}"
        collection.objects.link(lod)
        mod = lod.modifiers.new("Decimate", "DECIMATE")
        mod.ratio = r
        mod.use_collapse_triangulate = True
        bpy.context.view_layer.objects.active = lod
        bpy.ops.object.modifier_apply(modifier=mod.name)
        lod.parent = parent
        out.append(lod)
    return out
