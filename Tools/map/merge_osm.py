"""Merge OSM API tiles into one .osm (dedupe by id) and report landmark positions.
usage: python -I merge_osm.py out.osm S W N E tile1.osm tile2.osm ...
"""
import sys, re
import xml.etree.ElementTree as ET

out, S, W, N, E, *tiles = sys.argv[1:]
S, W, N, E = map(float, (S, W, N, E))
nodes, ways, rels = {}, {}, {}
for t in tiles:
    root = ET.parse(t).getroot()
    if root.tag != "osm":
        sys.exit(f"{t}: not OSM XML (root {root.tag})")
    for el in root:
        bucket = {"node": nodes, "way": ways, "relation": rels}.get(el.tag)
        if bucket is not None:
            bucket.setdefault(el.get("id"), el)

# Clip to the box: keep a way if any of its nodes is inside (edge-crossing features stay whole),
# keep a relation if any member is kept, keep nodes that are inside or used by kept ways.
def inside(n):
    la, lo = float(n.get("lat")), float(n.get("lon"))
    return S <= la <= N and W <= lo <= E
ways = {k: w for k, w in ways.items()
        if any(nd.get("ref") in nodes and inside(nodes[nd.get("ref")]) for nd in w.findall("nd"))}
used = {nd.get("ref") for w in ways.values() for nd in w.findall("nd")}
rels = {k: r for k, r in rels.items()
        if any((m.get("type") == "way" and m.get("ref") in ways) or
               (m.get("type") == "node" and m.get("ref") in nodes and inside(nodes[m.get("ref")]))
               for m in r.findall("member"))}
nodes = {k: n for k, n in nodes.items() if k in used or inside(n)}

root = ET.Element("osm", version="0.6", generator="MargallaDrive merge")
ET.SubElement(root, "bounds", minlat=str(S), minlon=str(W), maxlat=str(N), maxlon=str(E))
for bucket in (nodes, ways, rels):
    for k in sorted(bucket, key=int):
        root.append(bucket[k])
ET.ElementTree(root).write(out, encoding="utf-8", xml_declaration=True)

def tags(el):
    return {t.get("k"): t.get("v") for t in el.findall("tag")}

missing = [nd.get("ref") for w in ways.values() for nd in w.findall("nd") if nd.get("ref") not in nodes]
counts = {"buildings": 0, "highways": 0, "landuse/leisure": 0, "trees": 0}
for w in ways.values():
    tg = tags(w)
    if "building" in tg: counts["buildings"] += 1
    if "highway" in tg: counts["highways"] += 1
    if "landuse" in tg or "leisure" in tg: counts["landuse/leisure"] += 1
counts["trees"] = sum(1 for n in nodes.values() if tags(n).get("natural") == "tree")
print(f"nodes={len(nodes)} ways={len(ways)} relations={len(rels)} missing_node_refs={len(missing)}")
print(counts)

pat = re.compile(r"super market|jinnah super|blue area|jinnah avenue|f-6|f-7|kohsar|ataturk|nazim|7th avenue|9th avenue|khayaban|margalla road|school road|embassy", re.I)
def centroid(el):
    if el.tag == "node":
        return float(el.get("lat")), float(el.get("lon"))
    pts = [nodes[nd.get("ref")] for nd in el.findall("nd") if nd.get("ref") in nodes]
    if not pts: return None
    return sum(float(p.get("lat")) for p in pts) / len(pts), sum(float(p.get("lon")) for p in pts) / len(pts)
seen = set()
for el in list(nodes.values()) + list(ways.values()) + list(rels.values()):
    nm = tags(el).get("name", "") or tags(el).get("name:en", "")
    if nm and pat.search(nm) and nm not in seen:
        c = centroid(el) if el.tag != "relation" else None
        seen.add(nm)
        if c:
            x = (c[1] - W) / (E - W) * 2000; y = (c[0] - S) / (N - S) * 2000
            print(f"  {nm[:45]:45s} {el.tag:8s} x={x:6.0f} m  y={y:6.0f} m")
        else:
            print(f"  {nm[:45]:45s} {el.tag}")
