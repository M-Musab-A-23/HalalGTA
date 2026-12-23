"""Turn the raw Blosm import into game-ready chunks (Blender 5.3, background mode).

    blender -b Blender/Map/IslamabadSlice_raw.blend --python Tools/map/build_slice.py

1. Drops Blosm helper objects, converts road curves to meshes, applies transforms, and
   smooths the SRTM terrain (canopy/building bumps), drapes roads/paths/green/water onto it
   (some Blosm areas arrive undraped, ~40 m up) and moves each building with the ground.
2. Merges everything into six layers: Ground, Buildings, Roads, Paths, Green, Water,
   lifted a few centimetres apart so overlapping layers do not z-fight.
3. Renames materials to "Map ..." names (Unity remaps them to project materials).
4. World-scale planar UVs (facade tiles 4 m wide x one 3.2 m floor; ground/roads 8 m).
5. Splits into the 500 m chunks listed in Tools/map/area.py: faces by centroid, buildings whole
   (by the centre of each building's footprint), so chunks never leave gaps.
6. Exports Assets/Art/Map/IslamabadSlice/Chunk_<row>_<col>.fbx (names: area.py)
   plus slice_manifest.json, and saves Blender/Map/IslamabadSlice.blend.
"""
import json
import math
import os
import sys
from collections import defaultdict

import bmesh
import bpy
from mathutils import Vector

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT_DIR = os.path.join(REPO, "Assets", "Art", "Map", "IslamabadSlice")
BLEND_OUT = os.path.join(REPO, "Blender", "Map", "IslamabadSlice.blend")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import area as A  # noqa: E402
FLOOR = 3.2

# layer -> (source object name patterns, material name, z lift in metres)
LAYERS = {
    "Ground":    (("Terrain",), "Map ground", 0.0),
    "Green":     (("_vegetation", "_forest"), "Map grass", 0.03),
    "Water":     (("_water",), "Map water", 0.04),
    "Paths":     (("_paths_", "_roads_pedestrian"), "Map paving", 0.06),
    "Roads":     (("_roads_",), "Map asphalt", 0.08),
    "Buildings": (("_buildings",), None, 0.0),
}
BUILDING_MATS = {"wall": "Map facade", "roof": "Map roof"}


def log(*a):
    sys.stdout.write(" ".join(str(x) for x in a) + "\n")
    sys.stdout.flush()


def layer_of(name):
    if name == "Terrain":
        return "Ground"
    for layer in ("Buildings", "Paths", "Roads", "Green", "Water"):
        if any(p in name for p in LAYERS[layer][0]):
            return layer
    return None


def material(name):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    return m


def select_only(objs):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]


# ---------------------------------------------------------------- 1a. grade separation, in the road curves
# 7th Avenue runs under four cross streets (Tools/map/grade_sep.py). Blosm's road curves are
# polylines whose points lie exactly on their own OSM way, so a point is unambiguous here (after
# conversion the roads are loose quads, and telling a bridge quad from the road under it proved
# fragile). Points on a sunk way are lowered by ENC x depth: that survives the conversion, and the
# drape in step 1b decodes it (terrain heights are 0-80 m, so the error is < 1 cm).
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import grade_sep as GS  # noqa: E402
from bl_ext.user_default.blosm.util.transverse_mercator import TransverseMercator as _TM  # noqa: E402

ENC = 10000.0
gs = GS.compute(os.path.join(REPO, "Blender", "Map", "Source", A.SOURCE),
                _TM(lat=bpy.context.scene["lat"], lon=bpy.context.scene["lon"]), lambda x, y: A.inside(x, y, 50))
_cut_ways = [w for w in gs["ways"].values() if max(w["depth"]) > 0.05]
for w in _cut_ways:
    xs = [p[0] for p in w["pts"]]
    ys = [p[1] for p in w["pts"]]
    w["bb0"] = (min(xs) - 1, min(ys) - 1, max(xs) + 1, max(ys) + 1)


def _on_way(w, x, y):
    b = w["bb0"]
    return b[0] <= x <= b[2] and b[1] <= y <= b[3] and GS.depth_at(w, x, y)[1] < 0.3


lowered_pts = 0
for ob in bpy.data.objects:
    if ob.type != "CURVE" or "_roads_" not in ob.name:
        continue
    mw = ob.matrix_world
    for sp in ob.data.splines:
        pts = list(sp.points) if sp.type == "POLY" else list(sp.bezier_points)
        world = [(mw @ Vector(p.co[:3])) for p in pts]
        for i, (p, wp) in enumerate(zip(pts, world)):
            for w in _cut_ways:
                if not _on_way(w, wp.x, wp.y):
                    continue
                # its neighbour must lie on the same way too (a bridge point that happens to fall on
                # the underpass line at the crossing is not on it for its neighbours)
                nbs = [world[j] for j in (i - 1, i + 1) if 0 <= j < len(world)]
                if not any(_on_way(w, q.x, q.y) for q in nbs):
                    continue
                d = GS.depth_at(w, wp.x, wp.y)[0]
                if d > 0.01:
                    if sp.type == "POLY":
                        p.co = (p.co[0], p.co[1], p.co[2] - ENC * d, p.co[3])
                    else:
                        p.co.z -= ENC * d
                        p.handle_left.z -= ENC * d
                        p.handle_right.z -= ENC * d
                    lowered_pts += 1
                break
log("GRADE-SEP curve points lowered on sunk ways: %d" % lowered_pts)

# ---------------------------------------------------------------- 1. clean up
# The profile_* curves are the road curves' bevel shapes: convert the roads BEFORE removing them.
curves = [o for o in bpy.data.objects if o.type == "CURVE" and not o.name.startswith("profile_")]
if curves:
    select_only(curves)
    bpy.ops.object.convert(target="MESH")
for ob in list(bpy.data.objects):
    if ob.name.startswith("profile_") or ob.name == "Terrain_envelope":
        bpy.data.objects.remove(ob, do_unlink=True)
for ob in bpy.data.objects:
    if ob.type == "MESH" and layer_of(ob.name) in ("Roads", "Paths") and not ob.data.polygons:
        sys.exit("road layer %s has no faces after conversion" % ob.name)

meshes = [o for o in bpy.data.objects if o.type == "MESH"]
select_only(meshes)
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

# ---------------------------------------------------------------- 1b. smooth the terrain
# SRTM is a surface model: tree canopy and buildings show up as 10-20 m bumps, which made the
# roads heave like dunes. Smooth the terrain (Gaussian, SIGMA metres) and shift everything that
# Blosm draped on it by the same height change: road/path/area vertices one by one, buildings as
# whole units (by their footprint centre) so they never shear.
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree

SIGMA = 100.0
terrain = bpy.data.objects.get("Terrain")
if terrain is not None:
    tme = terrain.data
    raw_tree = BVHTree.FromPolygons([v.co.copy() for v in tme.vertices], [tuple(p.vertices) for p in tme.polygons])
    kd = KDTree(len(tme.vertices))
    for i, v in enumerate(tme.vertices):
        kd.insert((v.co.x, v.co.y, 0.0), i)
    kd.balance()
    zs = [v.co.z for v in tme.vertices]
    new_z = []
    for v in tme.vertices:
        wsum = zsum = 0.0
        for (_co, j, dist) in kd.find_range((v.co.x, v.co.y, 0.0), 2.5 * SIGMA):
            w = math.exp(-(dist * dist) / (2 * SIGMA * SIGMA))
            wsum += w
            zsum += w * zs[j]
        new_z.append(zsum / wsum)
    for (gx, gy, full, fade, sg) in A.REGRADE:
        base = list(new_z)
        for i, v in enumerate(tme.vertices):
            dd = math.hypot(v.co.x - gx, v.co.y - gy)
            if dd >= fade:
                continue
            wsum = zsum = 0.0
            for (_co, j, dist) in kd.find_range((v.co.x, v.co.y, 0.0), 2.0 * sg):
                w = math.exp(-(dist * dist) / (2 * sg * sg))
                wsum += w
                zsum += w * base[j]
            t = 1.0 if dd <= full else 1.0 - (dd - full) / (fade - full)
            new_z[i] = base[i] + (zsum / wsum - base[i]) * t
        log("REGRADE round (%d, %d)" % (gx, gy))
    # Level pads under the landmark models: flat out to one terrain cell past the pad, then blended.
    for m in A.LANDMARKS:
        px, py, pr = m["pad"]
        near = sorted((math.hypot(v.co.x - px, v.co.y - py), i) for i, v in enumerate(tme.vertices))
        # Average height of the wider site, not of its middle: raising a disc to hilltop height would
        # make the slopes round it steeper than the hill is.
        site = [new_z[i] for d_, i in near if d_ <= pr + 165]
        level = sum(site) / len(site)
        for d_, i in near:
            if d_ > pr + 165:
                break
            w = 1.0 if d_ <= pr + 45 else 1.0 - (d_ - pr - 45) / 120.0
            new_z[i] += (level - new_z[i]) * w
        log("PAD %s level %.1f m, radius %.0f m" % (m["prefab"], level, pr))
    bumps = max(abs(a - b) for a, b in zip(zs, new_z))
    for v, z in zip(tme.vertices, new_z):
        v.co.z = z
    tme.update()
    smooth_tree = BVHTree.FromPolygons([v.co.copy() for v in tme.vertices], [tuple(p.vertices) for p in tme.polygons])
    down = Vector((0, 0, -1))

    def delta(x, y):
        a = raw_tree.ray_cast(Vector((x, y, 5000)), down)[0]
        b = smooth_tree.ray_cast(Vector((x, y, 5000)), down)[0]
        return (b.z - a.z) if (a is not None and b is not None) else 0.0

    for ob in bpy.data.objects:
        if ob.type != "MESH" or ob is terrain:
            continue
        me = ob.data
        if "_buildings" in ob.name:
            bm = bmesh.new()
            bm.from_mesh(me)
            seen = set()
            for v0 in bm.verts:
                if v0.index in seen:
                    continue
                stack, isl = [v0], []
                seen.add(v0.index)
                while stack:
                    v = stack.pop()
                    isl.append(v)
                    for e in v.link_edges:
                        o = e.other_vert(v)
                        if o.index not in seen:
                            seen.add(o.index)
                            stack.append(o)
                lowz = min(v.co.z for v in isl)
                base = [v.co for v in isl if v.co.z < lowz + 0.5]
                d = delta(sum(p.x for p in base) / len(base), sum(p.y for p in base) / len(base))
                for v in isl:
                    v.co.z += d
            bm.to_mesh(me)
            bm.free()
        else:
            # Flat layers (roads, paths, green, water) are draped straight onto the smoothed
            # terrain. Some Blosm vegetation polygons arrive undraped (flat at the import height,
            # ~40 m up), so shifting by a delta is not enough. Long edges are split first so
            # large polygons follow the ground instead of cutting through it.
            bm = bmesh.new()
            bm.from_mesh(me)
            for _ in range(10):
                # Woods and parks can reach kilometres past the map: drop what is wholly outside.
                gone = []
                for f in bm.faces:
                    xs_, ys_ = [v.co.x for v in f.verts], [v.co.y for v in f.verts]
                    if not any(x1 > A.ORIGIN + c * A.CHUNK - 20 and x0 < A.ORIGIN + (c + 1) * A.CHUNK + 20 and
                               y1 > A.ORIGIN + r * A.CHUNK - 20 and y0 < A.ORIGIN + (r + 1) * A.CHUNK + 20
                               for (r, c) in A.CELLS for x0, x1, y0, y1 in ((min(xs_), max(xs_), min(ys_), max(ys_)),)):
                        gone.append(f)
                if gone:
                    bmesh.ops.delete(bm, geom=gone, context="FACES")
                # horizontal length: sunk-road vertices carry an encoded depth (z ~ -60 km) until below
                long_edges = [e for e in bm.edges
                              if math.hypot(e.verts[0].co.x - e.verts[1].co.x, e.verts[0].co.y - e.verts[1].co.y) > 12.0]
                if not long_edges:
                    break
                bmesh.ops.subdivide_edges(bm, edges=long_edges, cuts=1, use_grid_fill=False)
                bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 4])
            missed = 0
            for v in bm.verts:
                # depth encoded by step 1a (sunk 7th Avenue roads): z = height - ENC * depth
                cut = -v.co.z / ENC if v.co.z < -100.0 else 0.0
                hit = smooth_tree.ray_cast(Vector((v.co.x, v.co.y, 5000)), down)[0]
                if hit is None:
                    # past the terrain's edge: take the height at the nearest point of the edge
                    cx = max(A.MIN_X - 10, min(A.MAX_X + 10, v.co.x))
                    cy = max(A.MIN_Y - 10, min(A.MAX_Y + 10, v.co.y))
                    hit = smooth_tree.ray_cast(Vector((cx, cy, 5000)), down)[0] or \
                        smooth_tree.find_nearest(Vector((cx, cy, 40.0)))[0]
                    missed += 1
                if hit is not None:
                    v.co.z = hit.z - cut
                else:
                    v.co.z = (v.co.z + ENC * cut) + delta(v.co.x, v.co.y) - cut
            bm.to_mesh(me)
            bm.free()
            if missed:
                log("DRAPE %s: %d vertices past the terrain edge took the edge height" % (ob.name, missed))
        me.update()
    log("TERRAIN smoothed: sigma %.0f m, largest bump removed %.1f m, range now %.1f .. %.1f m"
        % (SIGMA, bumps, min(new_z), max(new_z)))

# ---------------------------------------------------------------- 2./3. layers + materials
by_layer = defaultdict(list)
for ob in meshes:
    lay = layer_of(ob.name)
    if lay is None:
        log("SKIP unknown object", ob.name)
        bpy.data.objects.remove(ob, do_unlink=True)
        continue
    by_layer[lay].append(ob)

# Surface of the roads AI traffic drives on (not service roads: those legitimately run into
# podiums, porches and drop-offs), captured before the road classes are merged into one layer.
DRIVEN = ("_roads_trunk", "_roads_primary", "_roads_secondary", "_roads_tertiary", "_roads_residential",
          "_roads_unclassified", "_roads_living_street", "_link")
_dv, _dp = [], []
for ob in by_layer.get("Roads", []):
    if any(s in ob.name for s in DRIVEN) and "_roads_service" not in ob.name:
        base = len(_dv)
        _dv += [v.co.copy() for v in ob.data.vertices]
        _dp += [tuple(base + i for i in p.vertices) for p in ob.data.polygons]
from mathutils.bvhtree import BVHTree as _BVH0  # noqa: E402
driven_tree = _BVH0.FromPolygons(_dv, _dp) if _dp else None

layers = {}
for lay, objs in by_layer.items():
    _, mat_name, lift = LAYERS[lay]
    for ob in objs:
        if lay == "Buildings":
            for i, slot in enumerate(ob.material_slots):
                base = slot.material.name if slot.material else "wall"
                ob.material_slots[i].material = material(BUILDING_MATS.get(base, "Map facade"))
        else:
            ob.data.materials.clear()
            ob.data.materials.append(material(mat_name))
    if len(objs) > 1:
        select_only(objs)
        bpy.ops.object.join()
    ob = bpy.context.view_layer.objects.active if len(objs) > 1 else objs[0]
    ob.name = ob.data.name = lay
    if lift:
        for v in ob.data.vertices:
            v.co.z += lift
    layers[lay] = ob

# Remove orphan Blosm materials so only Map ... names get exported.
for m in list(bpy.data.materials):
    if not m.name.startswith("Map ") and m.users == 0:
        bpy.data.materials.remove(m)

# ---------------------------------------------------------------- 2b. grade separation (7th Avenue cut)
# Where two driven roads cross in OSM without sharing a node, one passes over the other; here that
# is 7th Avenue under four cross streets. Tools/map/grade_sep.py gives each road point its depth.
# Road strips (one island per OSM way) are lowered along their own way; bridge strips stay up. The
# terrain is refined near the cut and lowered with a steep side slope; green, water and paths follow.
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import grade_sep as GS  # noqa: E402
from bl_ext.user_default.blosm.util.transverse_mercator import TransverseMercator as _TM  # noqa: E402
from mathutils.kdtree import KDTree as _KDT  # noqa: E402

CUT_SLOPE = 6.0          # m over which the cut side rises back to street level
CUT_EDGE = 1.0           # m of level verge beside the sunk carriageway
SIDE_LEN = 2.5           # terrain edge length on the cut sides (3.5 m left green 1.65 m off the slope)
upper_islands = set()    # Roads vertex indices on bridge decks (exempt from the float check)
if terrain is not None and layers.get("Roads") is not None:
    gs = GS.compute(os.path.join(REPO, "Blender", "Map", "Source", A.SOURCE),
                    _TM(lat=bpy.context.scene["lat"], lon=bpy.context.scene["lon"]), lambda x, y: A.inside(x, y, 50))
    cutways = [w for w in gs["ways"].values() if max(w["depth"]) > 0.05]
    upways = [w for w in gs["ways"].values() if w["upper"]]

    def _bbox(w, pad):
        xs = [p[0] for p in w["pts"]]
        ys = [p[1] for p in w["pts"]]
        return (min(xs) - pad, min(ys) - pad, max(xs) + pad, max(ys) + pad)

    for w in cutways + upways:
        w["bb"] = _bbox(w, w["width"] / 2 + CUT_EDGE + CUT_SLOPE + 4)

    def _near(ws, x, y):
        best = None
        for w in ws:
            b = w["bb"]
            if not (b[0] <= x <= b[2] and b[1] <= y <= b[3]):
                continue
            d, lat = GS.depth_at(w, x, y)
            if best is None or lat < best[2]:
                best = (w, d, lat)
        return best

    # samples every ~2 m along the cut ways: (x, y) -> depth, half width
    samples = []
    for w in cutways:
        for (ax, ay), (bx, by), da, db in zip(w["pts"], w["pts"][1:], w["depth"], w["depth"][1:]):
            if max(da, db) <= 0.05:
                continue
            n = max(1, int(math.dist((ax, ay), (bx, by)) / 2.0))
            for k in range(n + 1):
                t = k / n
                samples.append((ax + (bx - ax) * t, ay + (by - ay) * t, da + (db - da) * t, w["width"] / 2))
    cut_kd = _KDT(len(samples))
    for i, s in enumerate(samples):
        cut_kd.insert((s[0], s[1], 0.0), i)
    cut_kd.balance()
    reach = max((s[3] for s in samples), default=4.0) + CUT_EDGE + CUT_SLOPE

    def ground_cut(x, y):
        """How far the ground at (x, y) is lowered: full depth over the carriageway and verge, then
        back to 0 across the cut side."""
        # On (or right beside) a sunk carriageway the ground takes that carriageway's own depth, so a
        # shallower slip road beside the deeper main cut is not left standing above a lower floor;
        # elsewhere the deepest cut side wins.
        co, i, dist = cut_kd.find((x, y, 0.0))
        if i is not None and dist <= samples[i][3] + CUT_EDGE:
            return samples[i][2]
        best = 0.0
        for (_co, i, dist) in cut_kd.find_range((x, y, 0.0), reach):
            sx, sy, d, hw = samples[i]
            w = 1.0 if dist <= hw + CUT_EDGE else max(0.0, 1.0 - (dist - hw - CUT_EDGE) / CUT_SLOPE)
            best = max(best, d * w)
        return best

    def needed_len(m, half_len):
        """Edge length the cut needs around midpoint m: fine (2.5 m) where the edge passes through a
        cut side, 8 m on the trench floor (it drops evenly), no refinement where the cut is shallow.
        (A uniform 2 m mesh along the whole corridor cost 83k triangles.)"""
        # Every deep sample the edge passes near counts, not just the nearest one: a long terrain edge
        # with one end in the cut otherwise slants down across ground that should stay level.
        res = 1e9
        for (_co, i, dist) in cut_kd.find_range((m.x, m.y, 0.0), half_len + reach + 1.0):
            sx, sy, d, hw = samples[i]
            if d < 0.3:
                continue
            inner, outer = hw + CUT_EDGE, hw + CUT_EDGE + CUT_SLOPE
            if dist - half_len <= outer + 1.0 and dist + half_len >= inner - 1.0:
                return SIDE_LEN
            if dist + half_len <= inner:
                res = min(res, 8.0)
        return res

    def refine(ob, rounds=6):
        bm = bmesh.new()
        bm.from_mesh(ob.data)
        for _ in range(rounds):
            todo = []
            for e in bm.edges:
                L = e.calc_length()
                if L <= SIDE_LEN:
                    continue
                m = (e.verts[0].co + e.verts[1].co) / 2
                if L > needed_len(m, L / 2):
                    todo.append(e)
            if not todo:
                break
            bmesh.ops.subdivide_edges(bm, edges=todo, cuts=1, use_grid_fill=False)
            bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 3],
                                  quad_method="BEAUTY", ngon_method="BEAUTY")
        # Splitting the coarse 30 m terrain leaves fans of sliver triangles that shade as dark
        # streaks; flip edges in the refined area towards well-shaped (Delaunay-like) triangles.
        # Done before lowering, on near-flat ground, so the shapes are judged in plan.
        band = [f for f in bm.faces if needed_len(f.calc_center_median(), 0.0) < 1e9]
        if band:
            edges = list({e for f in band for e in f.edges})
            bmesh.ops.beautify_fill(bm, faces=band, edges=edges, use_restrict_tag=False, method="AREA")
        bm.to_mesh(ob.data)
        bm.free()

    # terrain and the flat area layers: refine near the cut, then lower
    lowered = {}
    for lay in ("Ground", "Green", "Water", "Paths"):
        ob = layers.get(lay)
        if ob is None or not samples:
            continue
        refine(ob)
        n = 0
        for v in ob.data.vertices:
            c = ground_cut(v.co.x, v.co.y)
            if c > 0.0:
                v.co.z -= c
                n += 1
        ob.data.update()
        lowered[lay] = n

    # Road strips were already lowered in their curves (step 1a), so nothing to classify here.

    # A triangle with one corner on the cut side slants across the edge of the carriageway, so grass
    # and earth showed through the tarmac. Sample every sunk road strip (~0.75 m) and push whatever
    # stands above it down to just below the road.
    def sunk_road_points():
        tme0 = terrain.data
        floor = BVHTree.FromPolygons([v.co.copy() for v in tme0.vertices], [tuple(p.vertices) for p in tme0.polygons])
        rme0 = layers["Roads"].data
        pts = []
        for poly in rme0.polygons:
            c = poly.center
            if max(ground_cut(q.x, q.y) for q in [c] + [rme0.vertices[i].co for i in poly.vertices]) <= 0.0:
                continue
            g = floor.ray_cast(Vector((c.x, c.y, 5000)), down)[0]
            if g is None or c.z > g.z + 2.0:
                continue                                   # bridge deck
            co = [rme0.vertices[i].co for i in poly.vertices]
            for a, b, d in ((co[0], co[k], co[k + 1]) for k in range(1, len(co) - 1)):
                n = max(1, math.ceil(max((b - a).length, (d - a).length, (d - b).length) / 0.75))
                for i in range(n + 1):
                    for j in range(n + 1 - i):
                        pts.append(a + (b - a) * (i / n) + (d - a) * (j / n))
        return pts

    from mathutils.interpolate import poly_3d_calc
    road_pts = sunk_road_points() if samples else []

    def relay(ob, gap):
        """Lay a flat layer on the corrected cut ground again, splitting triangles that still stand
        above the tarmac until their edges are ~1 m (pushing coarse ones down would drag them under
        the cut side)."""
        gme = terrain.data
        gtree = BVHTree.FromPolygons([v.co.copy() for v in gme.vertices], [tuple(p.vertices) for p in gme.polygons])
        lift = LAYERS[ob.name][2]

        def lay_down(verts):
            for v in verts:
                if ground_cut(v.co.x, v.co.y) > 0.0:
                    h = gtree.ray_cast(Vector((v.co.x, v.co.y, 5000)), down)[0]
                    if h is not None:
                        v.co.z = h.z + lift

        bm = bmesh.new()
        bm.from_mesh(ob.data)
        lay_down(bm.verts)
        for _ in range(6):
            bm.faces.ensure_lookup_table()
            tree = BVHTree.FromBMesh(bm)
            bad = set()
            for p in road_pts:
                hit, _n, fi, _d = tree.ray_cast(Vector((p.x, p.y, 5000)), down)
                if hit is not None and hit.z > p.z - gap + 0.005:
                    bad.add(fi)
            edges = list({e for fi in bad for e in bm.faces[fi].edges if e.calc_length() > 1.0})
            if not edges:
                break
            known = set(bm.verts)
            bmesh.ops.subdivide_edges(bm, edges=edges, cuts=1, use_grid_fill=False)
            bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 3])
            lay_down([v for v in bm.verts if v not in known])
        bm.to_mesh(ob.data)
        bm.free()
        ob.data.update()

    poke_log = []
    for lay, gap in (("Ground", 0.06), ("Green", 0.03), ("Water", 0.03), ("Paths", 0.03)):
        ob = layers.get(lay)
        if ob is None or not road_pts:
            continue
        me0 = ob.data
        if lay != "Ground":
            relay(ob, gap)
        polys = [tuple(p.vertices) for p in me0.polygons]
        first = left = 0
        for rnd in range(20):
            tree = BVHTree.FromPolygons([v.co.copy() for v in me0.vertices], polys)
            push = {}
            left = 0
            for p in road_pts:
                hit, _n, fi, _d = tree.ray_cast(Vector((p.x, p.y, 5000)), down)
                if hit is None or hit.z <= p.z - gap + 0.005:
                    continue
                left += 1
                # Only the corners above the road move, each in proportion to its height over it,
                # just enough to clear this point: the trench floor itself is not dug deeper.
                target = p.z - gap
                co = [me0.vertices[vi].co for vi in polys[fi]]
                over = [max(0.0, q.z - target) for q in co]
                share = sum(w * o for w, o in zip(poly_3d_calc(co, hit), over))
                if share <= 1e-6:
                    continue
                f = min(1.0, (hit.z - target) / share)
                for vi, o in zip(polys[fi], over):
                    if o > 0.0:
                        push[vi] = max(push.get(vi, 0.0), o * f)
            if rnd == 0:
                first = left
            if not left:
                break
            for vi, dz in push.items():
                me0.vertices[vi].co.z -= dz
        me0.update()
        poke_log.append("%s %d -> %d" % (lay, first, left))
    log("ROAD-CLEAR %d points on sunk roads; points with another layer above the tarmac: %s"
        % (len(road_pts), ", ".join(poke_log)))

    # buildings standing in the cut band would float: report them
    bld = layers.get("Buildings")
    in_band = 0
    if bld is not None:
        for v in bld.data.vertices:
            if ground_cut(v.co.x, v.co.y) > 0.3:
                in_band += 1
    tme = terrain.data
    smooth_tree = BVHTree.FromPolygons([v.co.copy() for v in tme.vertices], [tuple(p.vertices) for p in tme.polygons])
    log("GRADE-SEP %d crossings, %d roads lowered (max %.1f m, road strips lowered in their curves); "
        "area vertices lowered %s; building vertices in the cut band: %d"
        % (len(gs["crossings"]), len(cutways), max((max(w["depth"]) for w in cutways), default=0.0),
           lowered, in_band))

# ---------------------------------------------------------------- 2c. bridge decks and parapets
# Road quads standing 2 m+ above the ground over the cut are bridge deck. Each gets a 1 m concrete
# slab under it, and the outer edges of each bridge carriageway get a 1 m parapet wall. An edge is
# "outer" when it runs along its road and both ends sit at the largest offset from the centreline,
# so no wall is put across the road where a deck piece ends. New layer: Bridges ("Map concrete").
SLAB, PARAPET_H, PARAPET_T = 1.0, 1.0, 0.25
if terrain is not None and "gs" in globals() and layers.get("Roads") is not None:
    upw = [w for w in gs["ways"].values() if w["upper"]]
    for w in upw:
        xs = [p[0] for p in w["pts"]]
        ys = [p[1] for p in w["pts"]]
        w["bb2"] = (min(xs) - 8, min(ys) - 8, max(xs) + 8, max(ys) + 8)
    level_ways = [w for w in gs["ways"].values() if max(w["depth"]) < 0.05 and w["highway"] not in ("service", "busway")]
    for w in level_ways:
        xs = [p[0] for p in w["pts"]]
        ys = [p[1] for p in w["pts"]]
        w["bb3"] = (min(xs) - 3, min(ys) - 3, max(xs) + 3, max(ys) + 3)
    rme = layers["Roads"].data
    vs = rme.vertices
    roads_tree = BVHTree.FromPolygons([v.co.copy() for v in vs], [tuple(p.vertices) for p in rme.polygons])

    def more_road_beyond(x, y, z):
        """Another road surface at about deck level just past this edge (a slip road merging on the
        deck): no wall there, it would stand across the lanes."""
        hit = roads_tree.ray_cast(Vector((x, y, z + 2.0)), down)
        return hit[0] is not None and abs(hit[0].z - z) < 0.6

    nb = bmesh.new()

    def deck_face(points, want):
        """Face looking towards `want`. Set explicitly: recalculating normals only guesses on loose
        faces and had turned the slab undersides upwards, so they were invisible from the underpass."""
        f = nb.faces.new([nb.verts.new(p) for p in points])
        f.normal_update()
        if f.normal.dot(want) < 0:
            f.normal_flip()

    up_v, down_v = Vector((0, 0, 1)), Vector((0, 0, -1))
    deck_faces = parapets = merged = joints = 0
    for poly in rme.polygons:
        c = poly.center
        if ground_cut(c.x, c.y) <= 0.5:
            continue
        g = smooth_tree.ray_cast(Vector((c.x, c.y, 5000)), down)[0]
        if g is None or c.z < g.z + 2.0:
            continue                                   # not standing over the cut: not deck
        cands = [w for w in upw if w["bb2"][0] <= c.x <= w["bb2"][2] and w["bb2"][1] <= c.y <= w["bb2"][3]]
        if not cands:
            continue
        own = min(cands, key=lambda w: GS.depth_at(w, c.x, c.y)[1])
        deck_faces += 1
        cos = [vs[i].co.copy() for i in poly.vertices]
        lats = [GS.depth_dir_at(own, p.x, p.y) for p in cos]
        outer = max(l[1] for l in lats)
        # slab: underside (facing down) + fascia along outer edges
        deck_face([(p.x, p.y, p.z - SLAB) for p in cos], down_v)
        n = len(cos)
        # Joint plates: where two road strips meet at a bend the outer side leaves an open wedge
        # (0.1 - 0.25 m) through the deck. A 1 m wide concrete plate just under each cross edge closes it.
        pn = poly.normal
        for k in range(n):
            a, b = cos[k], cos[(k + 1) % n]
            el = math.hypot(b.x - a.x, b.y - a.y)
            dx, dy = GS.depth_dir_at(own, (a.x + b.x) / 2, (a.y + b.y) / 2)[2]
            if el < 0.3 or abs((b.x - a.x) / el * dx + (b.y - a.y) / el * dy) > 0.5:
                continue                                   # runs along the road: not a joint
            px, py = -(b.y - a.y) / el, (b.x - a.x) / el
            plate = []
            for p, s in ((a, -0.5), (b, -0.5), (b, 0.5), (a, 0.5)):
                x, y = p.x + px * s, p.y + py * s
                z = p.z - (pn.x * (x - p.x) + pn.y * (y - p.y)) / pn.z if abs(pn.z) > 0.5 else p.z
                plate.append((x, y, z - 0.05))
            deck_face(plate, up_v)
            deck_face([(p[0], p[1], p[2] - 0.05) for p in plate], down_v)
            joints += 1
        for k in range(n):
            a, b = cos[k], cos[(k + 1) % n]
            la, lb = lats[k], lats[(k + 1) % n]
            ex, ey = b.x - a.x, b.y - a.y
            el = math.hypot(ex, ey)
            if el < 0.3:
                continue
            dx, dy = la[2]
            along = abs(ex / el * dx + ey / el * dy) > 0.85
            if not (along and la[1] > outer - 0.3 and lb[1] > outer - 0.3 and outer > 1.0):
                continue
            # outward unit normal (away from the road centreline) in plan
            nx, ny = -ey / el, ex / el
            mid_x, mid_y = (a.x + b.x) / 2, (a.y + b.y) / 2
            if GS.depth_at(own, mid_x + nx * 0.5, mid_y + ny * 0.5)[1] < GS.depth_at(own, mid_x, mid_y)[1]:
                nx, ny = -nx, -ny
            # Another strip lying over this edge (a slip road joining at a slant) also keeps it open.
            def other_strip(u, off):
                x, y, z = a.x + ex * u + nx * off, a.y + ey * u + ny * off, a.z + (b.z - a.z) * u
                top = z + 2.0
                for _ in range(4):
                    h, _n, fi, _d = roads_tree.ray_cast(Vector((x, y, top)), down)
                    if h is None or h.z < z - 0.6:
                        return False
                    if fi != poly.index:
                        return True
                    top = h.z - 0.001
                return False
            in_a_lane = any(
                w["bb3"][0] <= a.x + ex * u <= w["bb3"][2] and w["bb3"][1] <= a.y + ey * u <= w["bb3"][3]
                and GS.depth_at(w, a.x + ex * u, a.y + ey * u)[1] < 2.7
                for w in level_ways for u in (0.0, 0.2, 0.4, 0.6, 0.8, 1.0))
            if in_a_lane or more_road_beyond(mid_x + nx * 0.5, mid_y + ny * 0.5, (a.z + b.z) / 2) or \
                    any(other_strip(u, off) for u in (0.15, 0.5, 0.85) for off in (-0.12, 0.5)):
                merged += 1
                continue
            # fascia (slab edge)
            out_v = Vector((nx, ny, 0))
            deck_face(((a.x, a.y, a.z), (b.x, b.y, b.z), (b.x, b.y, b.z - SLAB), (a.x, a.y, a.z - SLAB)), out_v)
            # parapet: a thin box on the deck edge
            ox, oy = -nx * PARAPET_T, -ny * PARAPET_T           # inward thickness
            box = [(a.x, a.y, a.z), (b.x, b.y, b.z), (b.x + ox, b.y + oy, b.z), (a.x + ox, a.y + oy, a.z)]
            hi = [(p[0], p[1], p[2] + PARAPET_H) for p in box]
            deck_face(hi, up_v)
            ab = Vector((ex / el, ey / el, 0))
            for k2, want in enumerate((out_v, ab, -out_v, -ab)):
                deck_face((box[k2], box[(k2 + 1) % 4], hi[(k2 + 1) % 4], hi[k2]), want)
            parapets += 1
    if deck_faces:
        me = bpy.data.meshes.new("Bridges")
        nb.to_mesh(me)
        me.materials.append(material("Map concrete"))
        bob = bpy.data.objects.new("Bridges", me)
        bpy.context.scene.collection.objects.link(bob)
        layers["Bridges"] = bob
    nb.free()
    log("BRIDGES deck pieces %d, joint plates %d, parapet segments %d, %d edges left open where another road joins on the deck"
        % (deck_faces, joints, parapets, merged))

# ---------------------------------------------------------------- 3a. no houses standing in the street
# Some imported OSM footprints (bulk building imports) are drawn overlapping the carriageway; cars
# then drive into their walls. A ground-level building whose footprint covers road surface more
# than ~0.5 m in from its walls is removed. Elevated structures (min_height) are left alone.
bld_ob = layers.get("Buildings")
down = Vector((0, 0, -1))
road_tree = driven_tree


def _osm_buildings():
    """(x, y, area, tags) of every OSM building, in scene metres, for the protection rule."""
    import xml.etree.ElementTree as ET
    from bl_ext.user_default.blosm.util.transverse_mercator import TransverseMercator
    proj = TransverseMercator(lat=bpy.context.scene["lat"], lon=bpy.context.scene["lon"])
    src = os.path.join(REPO, "Blender", "Map", "Source", A.SOURCE)
    root = ET.parse(src).getroot()
    nd = {n.get("id"): proj.fromGeographic(float(n.get("lat")), float(n.get("lon")))[:2] for n in root.iter("node")}
    out = []
    for w in root.iter("way"):
        t = {x.get("k"): x.get("v") for x in w.findall("tag")}
        if "building" not in t:
            continue
        poly = [nd[r.get("ref")] for r in w.findall("nd") if r.get("ref") in nd]
        if len(poly) < 3:
            continue
        a = 0.5 * abs(sum(x0 * y1 - x1 * y0 for (x0, y0), (x1, y1) in zip(poly, poly[1:] + poly[:1])))
        out.append((sum(p[0] for p in poly) / len(poly), sum(p[1] for p in poly) / len(poly), a, t))
    return out


def _protected(cx, cy, osm):
    """Towers (6+ levels) are never removed; lower ones drawn across a driven street are, by name."""
    best = min(osm, key=lambda b: (b[0] - cx) ** 2 + (b[1] - cy) ** 2, default=None)
    if best is None or math.hypot(best[0] - cx, best[1] - cy) > 15:
        return None
    t = best[3]
    levels = t.get("building:levels", "0")
    if levels.isdigit() and int(levels) >= 6:
        return t.get("name") or "%s levels, %.0f m2" % (levels, best[2])
    return None


if road_tree is not None and bld_ob is not None:
    osm_buildings = _osm_buildings()
    kept_landmarks = []
    replaced = 0
    bm = bmesh.new()
    bm.from_mesh(bld_ob.data)
    bm.verts.ensure_lookup_table()
    seen, drop_faces, dropped = set(), set(), []
    # What a car would hit: the lanes themselves, 2.6 m either side of every driven centreline, looked
    # up from above in the buildings. (The outline test below misses thin and concave overlaps.)
    bm.faces.ensure_lookup_table()
    b_tree = BVHTree.FromBMesh(bm)
    in_lane = set()
    for w in gs["ways"].values():
        if w["highway"] in ("service", "busway"):
            continue
        for (ax, ay), (bx, by) in zip(w["pts"], w["pts"][1:]):
            L = math.hypot(bx - ax, by - ay)
            for k in range(int(L) + 1):
                t = min(1.0, k / L) if L > 0 else 0.0
                for lat in (-2.6, -1.3, 0.0, 1.3, 2.6):
                    x = ax + (bx - ax) * t - (by - ay) / max(L, 1e-6) * lat
                    y = ay + (by - ay) * t + (bx - ax) / max(L, 1e-6) * lat
                    fi = b_tree.ray_cast(Vector((x, y, 5000)), down)[2]
                    if fi is not None:
                        in_lane.update(v.index for v in bm.faces[fi].verts)
    for v0 in bm.verts:
        if v0.index in seen:
            continue
        stack, isl = [v0], []
        seen.add(v0.index)
        while stack:
            v = stack.pop()
            isl.append(v)
            for e in v.link_edges:
                o = e.other_vert(v)
                if o.index not in seen:
                    seen.add(o.index)
                    stack.append(o)
        lowz = min(v.co.z for v in isl)
        gz = smooth_tree.ray_cast(Vector((isl[0].co.x, isl[0].co.y, 5000)), down)[0] if terrain is not None else None
        if gz is not None and lowz > gz.z + 3.5 and not any(
                math.hypot(isl[0].co.x - m["x"], isl[0].co.y - m["y"]) < m["clear"] for m in A.LANDMARKS):
            continue                                   # elevated (min_height): cars pass underneath
        base = [v.co for v in isl if v.co.z < lowz + 0.5]
        # OSM's own simple block of a landmark (building relations come in without tags on their ways)
        if any(math.hypot(sum(p.x for p in base) / len(base) - m["x"], sum(p.y for p in base) / len(base) - m["y"]) < m["clear"]
               for m in A.LANDMARKS):
            replaced += 1
            for v in isl:
                drop_faces.update(f.index for f in v.link_faces)
            continue
        # footprint polygon from the bottom ring, in order around its centre
        cx = sum(p.x for p in base) / len(base)
        cy = sum(p.y for p in base) / len(base)
        ring = sorted({(round(p.x, 2), round(p.y, 2)) for p in base}, key=lambda q: math.atan2(q[1] - cy, q[0] - cx))
        if len(ring) < 3:
            continue

        def inside(x, y):
            c = False
            for (x0, y0), (x1, y1) in zip(ring, ring[1:] + ring[:1]):
                if (y0 > y) != (y1 > y) and x < (x1 - x0) * (y - y0) / (y1 - y0) + x0:
                    c = not c
            return c

        def edge_dist(x, y):
            best = 1e9
            for (x0, y0), (x1, y1) in zip(ring, ring[1:] + ring[:1]):
                dx, dy = x1 - x0, y1 - y0
                l2 = dx * dx + dy * dy or 1e-9
                t = max(0.0, min(1.0, ((x - x0) * dx + (y - y0) * dy) / l2))
                best = min(best, math.hypot(x - x0 - t * dx, y - y0 - t * dy))
            return best

        xs = [q[0] for q in ring]
        ys = [q[1] for q in ring]
        on_road = 1 if any(v.index in in_lane for v in isl) else 0
        # Thin slivers over the road: walk every wall in 0.5 m steps and test a point 0.4 m inside it.
        for (x0, y0), (x1, y1) in zip(ring, ring[1:] + ring[:1]):
            L = math.hypot(x1 - x0, y1 - y0)
            for k in range(int(L / 0.5) + 1):
                t = min(1.0, k * 0.5 / L) if L > 0 else 0.0
                qx, qy = x0 + (x1 - x0) * t, y0 + (y1 - y0) * t
                ix, iy = cx - qx, cy - qy
                il = math.hypot(ix, iy) or 1.0
                px, py = qx + ix / il * 0.4, qy + iy / il * 0.4
                if inside(px, py) and road_tree.ray_cast(Vector((px, py, lowz + 50)), down)[0] is not None:
                    on_road += 1
                    break
            if on_road:
                break
        x = min(xs) + 0.5
        while x < max(xs) and on_road == 0:
            y = min(ys) + 0.5
            while y < max(ys):
                if inside(x, y) and edge_dist(x, y) >= 0.5 and \
                        road_tree.ray_cast(Vector((x, y, lowz + 50)), down)[0] is not None:
                    on_road += 1
                    break
                y += 1.0
            x += 1.0
        if on_road:
            why = _protected(cx, cy, osm_buildings)
            if why:
                kept_landmarks.append("%s at (%d, %d)" % (why, cx, cy))
                continue
            dropped.append((round(cx), round(cy)))
            for v in isl:
                drop_faces.update(f.index for f in v.link_faces)
    if drop_faces:
        bm.faces.ensure_lookup_table()
        bmesh.ops.delete(bm, geom=[bm.faces[i] for i in drop_faces], context="FACES")
        loose = [v for v in bm.verts if not v.link_faces]
        bmesh.ops.delete(bm, geom=loose, context="VERTS")
        bm.to_mesh(bld_ob.data)
    bm.free()
    log("LANDMARKS %d simple outlines replaced by models" % replaced)
    log("STREET-OVERLAP buildings removed: %d %s" % (len(dropped), dropped[:12]))
    if kept_landmarks:
        log("WARN landmark/large buildings overlapping a driven road, KEPT: %s" % "; ".join(kept_landmarks))

# ---------------------------------------------------------------- 3c. fill empty residential blocks
# OSM maps the streets of G-6/G-7 but few of the houses, so that part of the slice looked empty.
# Along residential/unclassified streets, where no mapped building stands within 30 m, place plain
# 2-3 storey houses (12 m frontage x 14 m deep) set back from the road. A plot is only used if it
# touches no road, path, green or water surface and no other building. Deterministic (fixed seed).
import random as _random  # noqa: E402
from mathutils.kdtree import KDTree as _KD  # noqa: E402

FILL_SEED, FRONT, DEEP, SETBACK, STEP = 6044, 12.0, 14.0, 4.0, 16.0
if bld_ob is not None and terrain is not None:
    rng = _random.Random(FILL_SEED)

    def _tree(names):
        vs, ps = [], []
        for n in names:
            o = layers.get(n)
            if o is None:
                continue
            base = len(vs)
            vs += [v.co.copy() for v in o.data.vertices]
            ps += [tuple(base + i for i in p.vertices) for p in o.data.polygons]
        return _BVH0.FromPolygons(vs, ps) if ps else None

    blocked_tree = _tree(["Roads", "Paths", "Green", "Water"])
    # existing buildings: footprint centres (KD-tree) and a 2 m occupancy grid of their bounding boxes
    occ = set()
    bm = bmesh.new()
    bm.from_mesh(bld_ob.data)
    kd_pts = []
    seen = set()
    bm.verts.ensure_lookup_table()
    for v0 in bm.verts:
        if v0.index in seen:
            continue
        stack, isl = [v0], []
        seen.add(v0.index)
        while stack:
            v = stack.pop()
            isl.append(v.co.copy())
            for e in v.link_edges:
                o = e.other_vert(v)
                if o.index not in seen:
                    seen.add(o.index)
                    stack.append(o)
        xs, ys = [p.x for p in isl], [p.y for p in isl]
        kd_pts.append(((min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2))
        for gx in range(int(min(xs) // 2) - 1, int(max(xs) // 2) + 2):
            for gy in range(int(min(ys) // 2) - 1, int(max(ys) // 2) + 2):
                occ.add((gx, gy))
    kd = _KD(max(1, len(kd_pts)))
    for i, (x, y) in enumerate(kd_pts):
        kd.insert((x, y, 0.0), i)
    kd.balance()

    wall_i = next((i for i, s in enumerate(bld_ob.material_slots) if s.material and s.material.name == "Map facade"), 0)
    roof_i = next((i for i, s in enumerate(bld_ob.material_slots) if s.material and s.material.name == "Map roof"), 0)

    # street centrelines from OSM (same projection as the meshes)
    import xml.etree.ElementTree as _ET  # noqa: E402
    from bl_ext.user_default.blosm.util.transverse_mercator import TransverseMercator as _TM  # noqa: E402
    _proj = _TM(lat=bpy.context.scene["lat"], lon=bpy.context.scene["lon"])
    _root = _ET.parse(os.path.join(REPO, "Blender", "Map", "Source", A.SOURCE)).getroot()
    _nd = {n.get("id"): _proj.fromGeographic(float(n.get("lat")), float(n.get("lon")))[:2] for n in _root.iter("node")}
    streets = []
    for w in _root.iter("way"):
        t = {x.get("k"): x.get("v") for x in w.findall("tag")}
        if t.get("highway") in ("residential", "unclassified", "living_street"):
            pts = [_nd[r.get("ref")] for r in w.findall("nd") if r.get("ref") in _nd]
            if len(pts) >= 2:
                streets.append(pts)

    def plot_free(cx, cy, ux, uy):
        """Plot centre (cx, cy), frontage direction (ux, uy): sample a 2 m grid over the footprint."""
        if any(math.hypot(cx - m["x"], cy - m["y"]) < 450 for m in A.LANDMARKS):
            return False                              # open grounds, no housing
        vx, vy = -uy, ux
        for a in range(-3, 4):
            for b in range(-3, 4):
                px = cx + ux * a * FRONT / 6 + vx * b * DEEP / 6
                py = cy + uy * a * FRONT / 6 + vy * b * DEEP / 6
                if not all(A.inside(px + ex, py + ey) for ex in (-20, 20) for ey in (-20, 20)):
                    return False
                if (int(px // 2), int(py // 2)) in occ:
                    return False
                if blocked_tree is not None and blocked_tree.ray_cast(Vector((px, py, 5000)), down)[0] is not None:
                    return False
        return True

    added = []
    nb = bmesh.new()
    for pts in streets:
        for (x0, y0), (x1, y1) in zip(pts, pts[1:]):
            L = math.hypot(x1 - x0, y1 - y0)
            if L < FRONT:
                continue
            ux, uy = (x1 - x0) / L, (y1 - y0) / L
            for k in range(int((L - FRONT) // STEP) + 1):
                d = FRONT / 2 + k * STEP
                sx, sy = x0 + ux * d, y0 + uy * d
                for side in (-1, 1):
                    off = 3.0 + SETBACK + DEEP / 2
                    cx, cy = sx - uy * side * off, sy + ux * side * off
                    if kd.find_range((cx, cy, 0.0), 30.0):
                        continue                      # a mapped building is near: leave the area as mapped
                    if not plot_free(cx, cy, ux, uy):
                        continue
                    hit = smooth_tree.ray_cast(Vector((cx, cy, 5000)), down)[0]
                    if hit is None:
                        continue
                    floors = rng.choice((2, 2, 2, 3))
                    h = floors * FLOOR + rng.uniform(-0.3, 0.4)
                    z0 = hit.z - 0.3
                    w2, d2 = FRONT / 2 - rng.uniform(0.5, 1.5), DEEP / 2 - rng.uniform(0.5, 1.5)
                    vx, vy = -uy * side, ux * side
                    corners = [(cx + ux * a * w2 + vx * b * d2, cy + uy * a * w2 + vy * b * d2)
                               for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
                    lo = [nb.verts.new((x, y, z0)) for x, y in corners]
                    hi = [nb.verts.new((x, y, z0 + h)) for x, y in corners]
                    for i in range(4):
                        nb.faces.new((lo[i], lo[(i + 1) % 4], hi[(i + 1) % 4], hi[i])).material_index = wall_i
                    nb.faces.new(hi).material_index = roof_i
                    for gx in range(int((cx - 9) // 2), int((cx + 9) // 2) + 1):
                        for gy in range(int((cy - 9) // 2), int((cy + 9) // 2) + 1):
                            occ.add((gx, gy))
                    added.append((round(cx), round(cy)))
    if added:
        bmesh.ops.recalc_face_normals(nb, faces=nb.faces)
        # append the generated houses to the Buildings layer
        bm.free()
        bm = bmesh.new()
        bm.from_mesh(bld_ob.data)
        tmp = bpy.data.meshes.new("_fill")
        nb.to_mesh(tmp)
        bm.from_mesh(tmp)
        bm.to_mesh(bld_ob.data)
        bpy.data.meshes.remove(tmp)
    nb.free()
    bm.free()
    south = sum(1 for _, y in added if y < -300)
    log("FILL generated houses: %d (%d south of y=-300, i.e. G-6/G-7)" % (len(added), south))

# ---------------------------------------------------------------- 3b. self-check: nothing floats
# Every vertex of the flat layers must lie on the ground (within 1 m, layer lifts are < 0.1 m).
if terrain is not None:
    worst_float = {}
    for lay in ("Roads", "Paths", "Green", "Water"):
        ob = layers.get(lay)
        if ob is None:
            continue
        w = 0.0
        # bridge decks span the 7th Avenue cut on purpose: they are not "floating"
        # (the two levels there are verified in Unity: headroom and lane-level tests)
        skip = set()
        if lay == "Roads" and "ground_cut" in globals():
            skip = {v.index for v in ob.data.vertices if ground_cut(v.co.x, v.co.y) > 0.3}
            # A road at street level right beside a cutting has its edge on the lip of the cut side.
            lips = {v.index for v in ob.data.vertices if v.index not in skip
                    and cut_kd.find((v.co.x, v.co.y, 0.0))[2] <= reach + 2.0}
            hang = [v.co.z - h.z for v in ob.data.vertices if v.index in lips
                    for h in [smooth_tree.ray_cast(Vector((v.co.x, v.co.y, 5000)), down)[0]] if h is not None and v.co.z - h.z > 1.0]
            log("CUT-LIP road vertices more than 1 m above the ground: %d (worst %.1f m)" % (len(hang), max(hang, default=0.0)))
            if len(hang) > 20:
                sys.exit("too many road edges hanging over cut sides")
            skip |= lips
        for v in ob.data.vertices:
            if v.index in skip:
                continue
            x = max(A.MIN_X - 10.0, min(A.MAX_X + 10.0, v.co.x))
            y = max(A.MIN_Y - 10.0, min(A.MAX_Y + 10.0, v.co.y))
            hit = smooth_tree.ray_cast(Vector((x, y, 5000)), down)[0]
            if hit is not None and abs(v.co.z - hit.z) > w:
                w = abs(v.co.z - hit.z)
                where = (round(v.co.x), round(v.co.y), round(v.co.z - hit.z, 2))
        worst_float[lay] = w
        if w > 0.5:
            log("FLOAT worst %s vertex at (%d, %d): %+.2f m from the ground" % ((lay,) + where))
            if "gs" in globals():
                for kind, ws in (("bridge", upways), ("cut", cutways)):
                    near = sorted(((GS.depth_at(x_, where[0], where[1])[1], x_) for x_ in ws), key=lambda t: t[0])[:2]
                    for lat_, w_ in near:
                        log("      nearest %s way '%s' %s: %.1f m away (half width %.1f)" % (kind, w_["name"], w_["highway"], lat_, w_["width"] / 2))
                log("      ground_cut there: %.2f m" % ground_cut(where[0], where[1]))
    log("FLOAT check (max distance from ground): " + ", ".join("%s %.2f m" % kv for kv in worst_float.items()))
    if any(w > 1.0 for w in worst_float.values()):
        sys.exit("floating or sunken geometry: %s" % worst_float)

# ---------------------------------------------------------------- 4. UVs
def planar_uvs(ob, facade):
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    uv = bm.loops.layers.uv.verify()
    for f in bm.faces:
        n = f.normal
        if facade and abs(n.z) < 0.5:
            # wall: u along the wall's horizontal direction, v per floor
            tx, ty = -n.y, n.x
            ln = math.hypot(tx, ty) or 1.0
            tx, ty = tx / ln, ty / ln
            for l in f.loops:
                p = l.vert.co
                l[uv].uv = ((p.x * tx + p.y * ty) / 4.0, p.z / FLOOR)
        else:
            s = 8.0 if not facade else 4.0
            for l in f.loops:
                p = l.vert.co
                l[uv].uv = (p.x / s, p.y / s)
    bm.to_mesh(ob.data)
    bm.free()

for lay, ob in layers.items():
    planar_uvs(ob, facade=(lay == "Buildings"))

# ---------------------------------------------------------------- 5. chunks
def cell(x, y):
    """Covered cell at (x, y); a face just outside the map (16 m) goes to the cell beside it."""
    for d in (0, 16):
        for dx, dy in ((0, 0), (-d, 0), (d, 0), (0, -d), (0, d), (-d, -d), (-d, d), (d, -d), (d, d)):
            rc = A.cell(x + dx, y + dy)
            if rc in A.CELLS:
                return rc
    return None


def face_cells(ob, whole_islands):
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.faces.ensure_lookup_table()
    out = [None] * len(bm.faces)
    if whole_islands:
        seen = set()
        for f in bm.faces:
            if f.index in seen:
                continue
            stack, island = [f], []
            seen.add(f.index)
            while stack:
                g = stack.pop()
                island.append(g.index)
                for e in g.edges:
                    for h in e.link_faces:
                        if h.index not in seen:
                            seen.add(h.index)
                            stack.append(h)
            verts = {v for i in island for v in bm.faces[i].verts}
            lowz = min(v.co.z for v in verts)
            base = [v.co for v in verts if v.co.z < lowz + 0.5] or [v.co for v in verts]
            x = sum(p.x for p in base) / len(base)
            y = sum(p.y for p in base) / len(base)
            # Edge buildings are kept whole by the clip; drop those whose footprint centre
            # lies outside the box so nothing overhangs the edge of the ground.
            rc = A.cell(x, y) if A.inside(x, y) else None
            for i in island:
                out[i] = rc
    else:
        for f in bm.faces:
            c = f.calc_center_median()
            out[f.index] = cell(c.x, c.y)
    bm.free()
    return out


def extract(ob, cells, rc, name):
    me = ob.data.copy()
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.faces.ensure_lookup_table()
    drop = [f for f in bm.faces if cells[f.index] != rc]
    bmesh.ops.delete(bm, geom=drop, context="FACES")
    loose = [v for v in bm.verts if not v.link_faces]
    bmesh.ops.delete(bm, geom=loose, context="VERTS")
    if not bm.faces:
        bm.free()
        bpy.data.meshes.remove(me)
        return None
    bm.to_mesh(me)
    bm.free()
    me.name = name
    new = bpy.data.objects.new(name, me)
    return new


cells_by_layer = {lay: face_cells(ob, whole_islands=(lay == "Buildings")) for lay, ob in layers.items()}

os.makedirs(OUT_DIR, exist_ok=True)
manifest = {
    "origin": {"lat": bpy.context.scene.get("lat"), "lon": bpy.context.scene.get("lon")},
    "cells": [A.name(rc) for rc in sorted(A.CELLS)], "chunkSize": A.CHUNK,
    "note": "Blender X = east, Y = north. Chunk_<row>_<col>, row 0 = south, col 0 = west.",
    "attribution": "Map data (c) OpenStreetMap contributors, ODbL. Elevation: SRTM (public domain).",
    "chunks": [],
}

chunk_col = bpy.data.collections.new("Chunks")
bpy.context.scene.collection.children.link(chunk_col)
total = 0
for r, c in sorted(A.CELLS):
    if True:
        cname = A.name((r, c))
        col = bpy.data.collections.new(cname)
        chunk_col.children.link(col)
        root = bpy.data.objects.new(cname, None)
        col.objects.link(root)
        parts, tris, zs = [], {}, []
        for lay, ob in layers.items():
            part = extract(ob, cells_by_layer[lay], (r, c), "%s_%s" % (cname, lay))
            if part is None:
                continue
            col.objects.link(part)
            part.parent = root
            part.data.calc_loop_triangles()
            tris[lay] = len(part.data.loop_triangles)
            zs += [v.co.z for v in part.data.vertices] if lay == "Ground" else []
            parts.append(part)
        n = sum(tris.values())
        total += n
        x0, y0 = A.ORIGIN + c * A.CHUNK, A.ORIGIN + r * A.CHUNK
        manifest["chunks"].append({
            "name": cname, "row": r, "col": c,
            "minX": x0, "minY": y0, "maxX": x0 + A.CHUNK, "maxY": y0 + A.CHUNK,
            "groundMinZ": round(min(zs), 2) if zs else None, "groundMaxZ": round(max(zs), 2) if zs else None,
            "tris": tris, "trisTotal": n,
        })
        # export this chunk
        select_only([root] + parts)
        bpy.ops.export_scene.fbx(
            filepath=os.path.join(OUT_DIR, cname + ".fbx"), use_selection=True,
            axis_forward="-Z", axis_up="Y", apply_unit_scale=True, use_mesh_modifiers=True,
            mesh_smooth_type="FACE", add_leaf_bones=False, bake_anim=False,
            object_types={"EMPTY", "MESH"})
        log("CHUNK", cname, "tris", n, tris)

# The merged layers stay in the .blend (hidden) as the editable source.
for ob in layers.values():
    ob.hide_set(True)
    ob.hide_render = True

manifest["trisTotal"] = total
with open(os.path.join(OUT_DIR, "slice_manifest.json"), "w", encoding="utf-8") as fh:
    json.dump(manifest, fh, indent=2)
log("TOTAL tris", total)
bpy.ops.wm.save_as_mainfile(filepath=BLEND_OUT, compress=True)
log("SAVED", BLEND_OUT)
