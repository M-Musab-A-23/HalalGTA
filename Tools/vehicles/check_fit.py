"""Fit check for vehicle details: lamps and rain gutters must sit on the body.

    blender -b --python Tools/vehicles/check_fit.py -- car_kohistan.py car_pothohar.py car_dhoke.py

Each car script runs up to its "assemble" section (parts still separate), then:
- Head and tail lamp lenses: a 3 x 3 grid on each lens front face is ray-cast along the lens normal.
  FAIL if any body part is in front of the lens (buried), if the centre or an edge middle is
  more than LAMP_FLUSH off the body (lamp standing off the nose), or if a corner overhangs a
  rounded nose by more than the lamp housing can close (housing depth - 10 mm: no see-through).
  Tail lamps sit at the rounded rear corners: there the edge middles count as corners.
- Rain gutters (objects named RainGutter*): every vertex within GUTTER_GAP of another part.
- Exhausts (objects named Exhaust*): the pipe must run into the body, not hang in the air.
Writes Verification/Vehicles/FitCheck.txt; exit code 1 if anything fails.
"""
import os
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

LAMP_FLUSH = 0.025
GUTTER_GAP = 0.003
HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
MARK = "# ------------------------------------------------------------- assemble"


def tree_of(objs):
    deps = bpy.context.evaluated_depsgraph_get()
    verts, polys = [], []
    for o in objs:
        ev = o.evaluated_get(deps)
        me = ev.to_mesh()
        base = len(verts)
        verts += [o.matrix_world @ v.co for v in me.vertices]
        polys += [tuple(base + i for i in p.vertices) for p in me.polygons]
        ev.to_mesh_clear()
    return BVHTree.FromPolygons(verts, polys) if polys else None


def check_car(script):
    src = open(script, encoding="utf-8").read()
    cut = src.find(MARK)
    if cut < 0:
        return False, ["%s: no assemble section" % os.path.basename(script)]
    exec(compile(src[:cut], script, "exec"), {"__file__": script, "__name__": "__main__"})
    meshes = [o for o in bpy.data.objects if o.type == "MESH" and not o.hide_render
              and not o.name.startswith("_")]
    lines, ok = [], True

    lenses = [o for o in meshes if o.name.startswith(("Headlamp_", "Taillamp_")) and o.name.endswith("_lens")]
    body = tree_of([o for o in meshes if not o.name.startswith(("Headlamp_", "Taillamp_"))])
    for lens in sorted(lenses, key=lambda o: o.name):
        bb = [Vector(c) for c in lens.bound_box]
        x0, x1 = min(c.x for c in bb), max(c.x for c in bb)
        z0, z1 = min(c.z for c in bb), max(c.z for c in bb)
        rear = lens.name.startswith("Taillamp_")            # faces -Y
        yf = min(c.y for c in bb) if rear else max(c.y for c in bb)
        mw = lens.matrix_world
        n = (mw.to_3x3() @ Vector((0, -1 if rear else 1, 0))).normalized()
        unit = bpy.data.objects.get(lens.name[:-len("_lens")] + "_unit")
        depth = (max(c[1] for c in unit.bound_box) - min(c[1] for c in unit.bound_box)) if unit else 0.06
        corner_limit = max(0.0, depth - 0.010)
        buried, flush_gap, corner_gap = 0, 0.0, 0.0
        # A lamp set in a hole cut through the body has nothing behind its middle: its gap is
        # measured on the body just outside the rim instead.
        recessed = bool(lens.get("recessed"))
        lo, hi = (-0.10, 1.10) if recessed else (0.05, 0.95)
        for fx in (lo, 0.5, hi):
            for fz in (lo, 0.5, hi):
                if recessed and fx == 0.5 and fz == 0.5:
                    continue
                p = mw @ Vector((x0 + (x1 - x0) * fx, yf, z0 + (z1 - z0) * fz))
                ahead = body.ray_cast(p + n * 0.001, n, 0.15)[0]
                if ahead is not None:
                    buried += 1
                behind = body.ray_cast(p, -n, 0.5)
                g = behind[3] if behind[0] is not None else 0.5
                if fx != 0.5 and fz != 0.5 or rear and (fx, fz) != (0.5, 0.5):
                    corner_gap = max(corner_gap, g)     # corners may overhang a rounded nose (tail lamps wrap the corner of the car)...
                else:
                    flush_gap = max(flush_gap, g)       # ...the centre and edge middles must sit flush
        good = buried == 0 and flush_gap <= LAMP_FLUSH and corner_gap <= corner_limit
        ok &= good
        lines.append("  %s %s: %d/9 lens points buried, centre/edge gap %.0f mm (limit %.0f), "
                     "corner gap %.0f mm (limit %.0f = housing depth - 10)"
                     % ("PASS" if good else "FAIL", lens.name, buried, flush_gap * 1000, LAMP_FLUSH * 1000,
                        corner_gap * 1000, corner_limit * 1000))

    gutters = [o for o in meshes if o.name.startswith("RainGutter")]
    rest = tree_of([o for o in meshes if not o.name.startswith("RainGutter")])
    for g in sorted(gutters, key=lambda o: o.name):
        # A rail is built from 4-vertex cross-sections. It touches the body where the body
        # surface passes through the section: section centre within half its size of the surface.
        mw = g.matrix_world
        vs = [mw @ v.co for v in g.data.vertices]
        worst = 0.0
        for i in range(0, len(vs) - 3, 4):
            ring = vs[i:i + 4]
            c = sum(ring, Vector()) / 4
            half = max((p - c).length for p in ring) / 1.4142
            hit = rest.find_nearest(c)
            d = hit[3] if hit[0] is not None else 1.0
            worst = max(worst, d - half)
        good = worst <= GUTTER_GAP
        ok &= good
        lines.append("  %s %s: largest gap between gutter and body %.1f mm (limit %.0f)"
                     % ("PASS" if good else "FAIL", g.name, max(0.0, worst) * 1000, GUTTER_GAP * 1000))
    pipes = [o for o in meshes if o.name.startswith("Exhaust")]
    if pipes:
        fixed = tree_of([o for o in meshes if not o.name.startswith("Exhaust") and not o.name.startswith("Wheel")])
        # every piece must touch the next, and at least one must run into the car
        trees = {o.name: tree_of([o]) for o in pipes}
        joined = {n for n, t in trees.items() if t.overlap(fixed)}
        while True:
            more = {n for n, t in trees.items() if n not in joined and any(t.overlap(trees[m]) for m in joined)}
            if not more:
                break
            joined |= more
        good = len(joined) == len(pipes)
        ok &= good
        loose = sorted(set(trees) - joined)
        lines.append("  %s Exhaust: %d pieces, %s" % ("PASS" if good else "FAIL", len(pipes),
                     "joined to the body" if good else "hanging in the air: " + ", ".join(loose)))
    if not lenses and not gutters and not pipes:
        lines.append("  (no headlamps or gutters found)")
    return ok, lines


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    scripts = [a if os.path.isabs(a) else os.path.join(HERE, a) for a in argv]
    report, all_ok = [], True
    for s in scripts:
        ok, lines = check_car(s)
        all_ok &= ok
        report.append("%s %s" % ("PASS" if ok else "FAIL", os.path.basename(s)))
        report += lines
    out = os.path.join(REPO, "Verification", "Vehicles", "FitCheck.txt")
    os.makedirs(os.path.dirname(out), exist_ok=True)
    with open(out, "w", encoding="utf-8") as fh:
        fh.write("\n".join(report) + "\n")
    sys.stdout.write("FITCHECK\n" + "\n".join(report) + "\n")
    sys.stdout.flush()
    sys.exit(0 if all_ok else 1)


main()
