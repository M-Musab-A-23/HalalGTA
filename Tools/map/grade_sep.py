"""Grade separation for the Islamabad slice: where two driven roads cross in OSM without sharing a
node, one passes over the other. In this slice that is 7th Avenue running under four cross streets
(College Road, Nazim-ud-Din Road, the Jinnah Avenue interchange, AKM Fazlul Haq Road). Blosm drapes
every road on the ground, so those crossings met at grade; this module works out how far each
road point must be lowered so the lower road runs through a cutting under the bridges.

Used by build_slice.py (to lower road strips and cut the terrain) and export_roads.py (so Unity
knows which roads are sunk and where the cut is). Pure Python, needs a projection with
fromGeographic(lat, lon) -> (x, y, z).

Rules
- The upper road of a crossing is the one tagged bridge=yes, else the higher layer. Upper roads are
  pinned at depth 0 everywhere.
- Every driven road is densified to <= STEP m. Points of a lower road within CORE m of a crossing
  get the full DEPTH.
- Depth then spreads outward along the road network, falling GRADE per metre (a 6.5 % ramp), so
  slip roads joining the cut ramp up too. Pinned (upper) roads never lower.
"""
import heapq
import math
import xml.etree.ElementTree as ET

DEPTH = 6.0      # m below street level at a crossing (5 m+ headroom for cars and the Metro)
CORE = 20.0      # m either side of a crossing kept at full depth
GRADE = 0.065    # ramp gradient
LINK_GRADE = 0.03  # slip roads: they often climb a hillside as well
STEEPEST = 0.11  # steepest drop of a slip road leaving a bridge road
TIE = 6.0        # m: road points this close belong to strips that overlap
STEP = 10.0      # densify roads to this spacing
DRIVE = {"primary", "primary_link", "secondary", "secondary_link", "tertiary", "tertiary_link",
         "unclassified", "residential", "living_street", "service", "busway", "trunk", "trunk_link"}
WIDTH = {"primary": 8.0, "primary_link": 8.0, "secondary": 8.0, "secondary_link": 8.0, "busway": 8.0,
         "trunk": 8.0, "trunk_link": 8.0}            # others 6 m, service 4 m


def width_of(highway):
    return WIDTH.get(highway, 4.0 if highway == "service" else 6.0)


def _layer(t):
    try:
        return int(t.get("layer", "0"))
    except ValueError:
        return 0


def _cross(p, q, r, s):
    d = (q[0] - p[0]) * (s[1] - r[1]) - (q[1] - p[1]) * (s[0] - r[0])
    if abs(d) < 1e-9:
        return None
    t = ((r[0] - p[0]) * (s[1] - r[1]) - (r[1] - p[1]) * (s[0] - r[0])) / d
    u = ((r[0] - p[0]) * (q[1] - p[1]) - (r[1] - p[1]) * (q[0] - p[0])) / d
    if 0 < t < 1 and 0 < u < 1:
        return (p[0] + t * (q[0] - p[0]), p[1] + t * (q[1] - p[1]))
    return None


def compute(osm_path, proj, covered):
    """Returns dict:
      ways:     {way_id: {"highway", "name", "pts": [(x, y)], "depth": [d per pt], "upper": bool}}
                (only driven ways; pts densified; depth 0 where not lowered)
      crossings:[(x, y, lower_way_id, upper_way_id)]
    """
    root = ET.parse(osm_path).getroot()
    nodes = {n.get("id"): proj.fromGeographic(float(n.get("lat")), float(n.get("lon")))[:2] for n in root.iter("node")}
    raw = []
    for w in root.iter("way"):
        t = {x.get("k"): x.get("v") for x in w.findall("tag")}
        if t.get("highway") not in DRIVE:
            continue
        refs = [n.get("ref") for n in w.findall("nd") if n.get("ref") in nodes]
        if len(refs) >= 2:
            raw.append((w.get("id"), t, refs))

    # 1. crossings without a shared node
    segs = [(i, a, b) for i, (_, _, refs) in enumerate(raw) for a, b in zip(refs, refs[1:])]
    crossings, lower, upper = [], set(), set()
    level = []                                             # crossings that stay at street level: (way, way, x, y)
    for i in range(len(segs)):
        wi, a, b = segs[i]
        p, q = nodes[a], nodes[b]
        for j in range(i + 1, len(segs)):
            wj, c, d = segs[j]
            if wi == wj or len({a, b, c, d}) < 4:
                continue
            r, s = nodes[c], nodes[d]
            if (max(p[0], q[0]) < min(r[0], s[0]) or max(r[0], s[0]) < min(p[0], q[0]) or
                    max(p[1], q[1]) < min(r[1], s[1]) or max(r[1], s[1]) < min(p[1], q[1])):
                continue
            x = _cross(p, q, r, s)
            if not x or not covered(x[0], x[1]):
                continue
            ti, tj = raw[wi][1], raw[wj][1]
            ki = (_layer(ti), ti.get("bridge") not in (None, "no"))
            kj = (_layer(tj), tj.get("bridge") not in (None, "no"))
            if ki == kj:
                level.append((raw[wi][0], raw[wj][0], x[0], x[1]))
                continue                                   # same level in OSM: leave as mapped
            if ti.get("highway", "").endswith("_link") and tj.get("highway", "").endswith("_link"):
                level.append((raw[wi][0], raw[wj][0], x[0], x[1]))
                continue                                   # two slip roads: too short to dive under each other
            lo, up = (wi, wj) if ki < kj else (wj, wi)
            crossings.append((x[0], x[1], raw[lo][0], raw[up][0]))
            lower.add(lo)
            upper.add(up)

    # 2. densified graph; real OSM nodes keep their ids so ways stay connected
    on_link = set()                                        # edges on motorway-style slip roads
    graph = {}                                             # key -> [(key, length)]
    pos = {}
    ways = {}
    for wi, (wid, t, refs) in enumerate(raw):
        keys, pts = [], []
        for k, (a, b) in enumerate(zip(refs, refs[1:])):
            pa, pb = nodes[a], nodes[b]
            n = max(1, math.ceil(math.dist(pa, pb) / STEP))
            if k == 0:
                keys.append(a)
                pts.append(pa)
            for m in range(1, n + 1):
                key = b if m == n else "%s:%d:%d" % (wid, k, m)
                pt = pb if m == n else (pa[0] + (pb[0] - pa[0]) * m / n, pa[1] + (pb[1] - pa[1]) * m / n)
                keys.append(key)
                pts.append(pt)
        for key, pt in zip(keys, pts):
            pos[key] = pt
            graph.setdefault(key, [])
        for ka, kb, pa, pb in zip(keys, keys[1:], pts, pts[1:]):
            L = math.dist(pa, pb)
            graph[ka].append((kb, L))
            graph[kb].append((ka, L))
            if t.get("highway") == "trunk_link":
                on_link.update(((ka, kb), (kb, ka)))
        ways[wid] = {"highway": t.get("highway"), "name": t.get("name:en") or t.get("name") or "",
                     "keys": keys, "pts": pts, "upper": wi in upper, "lower": wi in lower}

    # Roads crossing at street level without a shared node must be equally deep there, or one stands
    # as a step across the other: join their nearest points.
    for wa, wb, x, y in level:
        near = [min(((math.dist(pt, (x, y)), key) for key, pt in zip(ways[w]["keys"], ways[w]["pts"]))) for w in (wa, wb)]
        (da, ka), (db, kb) = near
        if ka != kb:
            L = math.dist(pos[ka], pos[kb]) * 0.2
            graph[ka].append((kb, L))
            graph[kb].append((ka, L))

    # Merging roads lie over each other for a while before they share a node: points of two roads
    # closer than TIE get (nearly) the same depth too, except around the bridges themselves.
    cells = {}
    for wid, w in ways.items():
        for key, pt in zip(w["keys"], w["pts"]):
            cells.setdefault((int(pt[0] // TIE), int(pt[1] // TIE)), []).append((key, pt, wid))
    for (gx, gy), here in cells.items():
        around = [q for dx in (-1, 0, 1) for dy in (-1, 0, 1) for q in cells.get((gx + dx, gy + dy), ())]
        for ka, pa, wa in here:
            for kb, pb, wb in around:
                if wa >= wb or ka == kb or math.dist(pa, pb) > TIE:
                    continue
                if any(math.dist(pa, (cx, cy)) < CORE + 15 for cx, cy, _, _ in crossings):
                    continue
                graph[ka].append((kb, math.dist(pa, pb)))
                graph[kb].append((ka, math.dist(pa, pb)))

    pinned = {k for w in ways.values() if w["upper"] for k in w["keys"]}

    # 3. full depth near each crossing on the lower road, then spread at GRADE (max-plus Dijkstra)
    depth = {}
    heap = []
    for (cx, cy, lo_id, _) in crossings:
        w = ways[lo_id]
        for key, pt in zip(w["keys"], w["pts"]):
            if key in pinned:
                continue
            if math.dist(pt, (cx, cy)) <= CORE and depth.get(key, 0.0) < DEPTH:
                depth[key] = DEPTH
                heapq.heappush(heap, (-DEPTH, key))
    while heap:
        nd, key = heapq.heappop(heap)
        d = -nd
        if d < depth.get(key, 0.0) - 1e-6:
            continue
        for other, L in graph[key]:
            if other in pinned:
                continue
            dd = d - (LINK_GRADE if (key, other) in on_link else GRADE) * L
            if dd > depth.get(other, 0.0) + 1e-6:
                depth[other] = dd
                heapq.heappush(heap, (-dd, other))

    # 4. Next to a pinned road a slip road may not drop faster than STEEPEST, or it becomes a cliff.
    away = {k: 0.0 for k in pinned}
    heap = [(0.0, k) for k in pinned]
    heapq.heapify(heap)
    while heap:
        far, key = heapq.heappop(heap)
        if far > away.get(key, 1e9) or far > DEPTH / STEEPEST:
            continue
        for other, L in graph[key]:
            if far + L < away.get(other, 1e9):
                away[other] = far + L
                heapq.heappush(heap, (far + L, other))
    for key in depth:
        depth[key] = min(depth[key], STEEPEST * away.get(key, 1e9))

    for w in ways.values():
        w["depth"] = [0.0 if k in pinned else round(max(0.0, depth.get(k, 0.0)), 3) for k in w["keys"]]
        w["width"] = width_of(w["highway"])
        del w["keys"]
    return {"ways": ways, "crossings": crossings}


def depth_at(way, x, y):
    """(depth, lateral distance) at the point of `way` nearest to (x, y)."""
    d, lat, _ = depth_dir_at(way, x, y)
    return d, lat


def depth_dir_at(way, x, y):
    """(depth, lateral distance, unit direction of the way there) at the nearest point of `way`."""
    best = (0.0, 1e9, (1.0, 0.0))
    pts, dep = way["pts"], way["depth"]
    for (ax, ay), (bx, by), da, db in zip(pts, pts[1:], dep, dep[1:]):
        dx, dy = bx - ax, by - ay
        l2 = dx * dx + dy * dy or 1e-9
        t = max(0.0, min(1.0, ((x - ax) * dx + (y - ay) * dy) / l2))
        d = math.hypot(x - ax - t * dx, y - ay - t * dy)
        if d < best[1]:
            L = math.sqrt(l2)
            best = (da + (db - da) * t, d, (dx / L, dy / L))
    return best
