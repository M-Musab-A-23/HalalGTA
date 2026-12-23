"""Merge OSM API tiles into the source of the whole map area (Tools/map/area.py).

    python -I Tools/map/merge_area.py Blender/Map/Source/slice_F6_F7_BlueArea.osm tile0.osm tile1.osm ...
    python -I Tools/map/fix_elevated.py Blender/Map/Source/islamabad_area.osm

The first file wins where elements repeat, so the corrected slice data stays as it was. Keeps ways
with at least one node in a covered cell and leaves out the outlines the landmark models replace.
"""
import math
import os
import sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import area as A  # noqa: E402

KX, KY = 111320.0 * math.cos(math.radians(A.LAT)), 110922.0
nodes, ways, rels = {}, {}, {}
for path in sys.argv[1:]:
    for el in ET.parse(path).getroot():
        bucket = {"node": nodes, "way": ways, "relation": rels}.get(el.tag)
        if bucket is not None:
            bucket.setdefault(el.get("id"), el)
pos = {k: ((float(n.get("lon")) - A.LON) * KX, (float(n.get("lat")) - A.LAT) * KY) for k, n in nodes.items()}


def refs(w):
    return [r.get("ref") for r in w.findall("nd") if r.get("ref") in pos]


keep, replaced = {}, 0
for k, w in ways.items():
    pts = [pos[r] for r in refs(w)]
    if not any(A.inside(*p) for p in pts):
        continue
    tags = {t.get("k") for t in w.findall("tag")}
    if tags & {"building", "building:part"}:
        cx, cy = sum(p[0] for p in pts) / len(pts), sum(p[1] for p in pts) / len(pts)
        if any(math.hypot(cx - m["x"], cy - m["y"]) < m["clear"] for m in A.LANDMARKS):
            replaced += 1
            continue
    keep[k] = w
used = {r for w in keep.values() for r in refs(w)}
rels = {k: r for k, r in rels.items() if any(m.get("type") == "way" and m.get("ref") in keep for m in r.findall("member"))}
nodes = {k: n for k, n in nodes.items() if k in used or A.inside(*pos[k])}

root = ET.Element("osm", version="0.6", generator="MargallaDrive merge")
ET.SubElement(root, "bounds", minlat=str(A.LAT + A.MIN_Y / KY), minlon=str(A.LON + A.MIN_X / KX),
              maxlat=str(A.LAT + A.MAX_Y / KY), maxlon=str(A.LON + A.MAX_X / KX))
for bucket in (nodes, keep, rels):
    for k in sorted(bucket, key=int):
        root.append(bucket[k])
out = os.path.join(HERE, "..", "..", "Blender", "Map", "Source", A.SOURCE)
ET.ElementTree(root).write(out, encoding="utf-8", xml_declaration=True)
sys.stdout.write("MERGED %d nodes, %d ways, %d relations; %d outlines replaced by landmark models\n" % (len(nodes), len(keep), len(rels), replaced))
