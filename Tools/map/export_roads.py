"""Export OSM road centrelines of the slice, in the same metres as the chunk meshes.

    blender -b --python Tools/map/export_roads.py
Uses Blosm's transverse Mercator with the slice origin from Blender/Map/IslamabadSlice.blend
(origin = box centre), so x = east, y = north match the Blender scene exactly.
Writes Assets/Art/Map/IslamabadSlice/slice_roads.json:
  {"origin": {...}, "roads": [{"id", "name", "highway", "oneway", "lanes", "points": [[x, y], ...], "xy": [...]}],
   "parking": [{"id", "name", "area", "cx", "cy", "axisX", "axisY", "xy": [...]}],
   "signals": [x0, y0, x1, y1, ...],   (OSM highway=traffic_signals nodes)
   "cuts": [{"id", "hw", "xy", "d"}], "cutCrossings": [x, y, ...], "cutEdge", "cutSlope"}
   (7th Avenue cut from Tools/map/grade_sep.py; each road also has "sunk": true/false)
Road parts outside the covered cells (Tools/map/area.py) are cut off at their edge. (A segment whose two ends are
both outside but which clips a corner of the box is dropped; OSM nodes are dense enough here.)
"""
import json
import os
import sys
import xml.etree.ElementTree as ET

import bpy

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import area as A  # noqa: E402

OSM = os.path.join(REPO, "Blender", "Map", "Source", A.SOURCE)
OUT = os.path.join(REPO, "Assets", "Art", "Map", "IslamabadSlice", "slice_roads.json")
DRIVABLE = {"motorway", "trunk", "primary", "secondary", "tertiary", "unclassified", "residential",
            "service", "motorway_link", "trunk_link", "primary_link", "secondary_link", "tertiary_link",
            "living_street"}

from bl_ext.user_default.blosm.util.transverse_mercator import TransverseMercator  # noqa: E402

LAT, LON = A.LAT, A.LON  # Blosm import origin, see import_slice.py
proj = TransverseMercator(lat=LAT, lon=LON)

root = ET.parse(OSM).getroot()
nodes = {n.get("id"): (float(n.get("lat")), float(n.get("lon"))) for n in root.iter("node")}


def clip(points):
    """Split a polyline into the parts inside the box (with exact crossing points)."""
    def inside(p):
        return A.inside(p[0], p[1])

    def cross(a_in, b_out):
        # point where the segment from an inside point to an outside point leaves the map
        lo, hi = 0.0, 1.0
        for _ in range(24):
            t = (lo + hi) / 2
            if A.inside(a_in[0] + (b_out[0] - a_in[0]) * t, a_in[1] + (b_out[1] - a_in[1]) * t):
                lo = t
            else:
                hi = t
        return (round(a_in[0] + (b_out[0] - a_in[0]) * lo, 2), round(a_in[1] + (b_out[1] - a_in[1]) * lo, 2))
    parts, cur = [], []
    for i, p in enumerate(points):
        if inside(p):
            if not cur and i > 0:
                cur.append(cross(p, points[i - 1]))
            cur.append(p)
        else:
            if cur:
                cur.append(cross(cur[-1], p))
                parts.append(cur)
                cur = []
    if cur:
        parts.append(cur)
    return [c for c in parts if len(c) >= 2]


roads = []
for w in root.iter("way"):
    t = {x.get("k"): x.get("v") for x in w.findall("tag")}
    hw = t.get("highway")
    if hw not in DRIVABLE:
        continue
    pts = []
    for nd in w.findall("nd"):
        ll = nodes.get(nd.get("ref"))
        if ll:
            x, y, _ = proj.fromGeographic(ll[0], ll[1])
            pts.append((round(x, 2), round(y, 2)))
    for k, part in enumerate(clip(pts)):
        roads.append({
            "id": "%s%s" % (w.get("id"), "" if k == 0 else "_%d" % k),
            "name": t.get("name:en") or t.get("name") or "",
            "highway": hw,
            "oneway": t.get("oneway") in ("yes", "1", "true") or hw.endswith("motorway"),
            "lanes": int(t["lanes"]) if t.get("lanes", "").isdigit() else 0,
            "points": [list(p) for p in part],
            "xy": [c for p in part for c in p],   # flat copy for Unity's JsonUtility
        })

# Parking areas (amenity=parking polygons) with centre and main axis, for parked cars.
import math  # noqa: E402
parking = []
for w in root.iter("way"):
    t = {x.get("k"): x.get("v") for x in w.findall("tag")}
    if t.get("amenity") != "parking":
        continue
    refs = [nd.get("ref") for nd in w.findall("nd")]
    if len(refs) < 4 or refs[0] != refs[-1]:
        continue
    pts = []
    for r in refs[:-1]:
        ll = nodes.get(r)
        if ll:
            x, y, _ = proj.fromGeographic(ll[0], ll[1])
            pts.append((x, y))
    if len(pts) < 3:
        continue
    # polygon area + centroid (shoelace)
    a = cx = cy = 0.0
    for (x0, y0), (x1, y1) in zip(pts, pts[1:] + pts[:1]):
        c = x0 * y1 - x1 * y0
        a += c
        cx += (x0 + x1) * c
        cy += (y0 + y1) * c
    if abs(a) < 1e-6:
        continue
    a *= 0.5
    cx /= 6 * a
    cy /= 6 * a
    if not A.inside(cx, cy):
        continue
    # main axis from the longest polygon edge
    best = max(zip(pts, pts[1:] + pts[:1]), key=lambda e: math.dist(e[0], e[1]))
    ang = math.atan2(best[1][1] - best[0][1], best[1][0] - best[0][0])
    parking.append({
        "id": w.get("id"), "name": t.get("name:en") or t.get("name") or "",
        "area": round(abs(a), 1), "cx": round(cx, 2), "cy": round(cy, 2),
        "axisX": round(math.cos(ang), 4), "axisY": round(math.sin(ang), 4),
        "xy": [round(c, 2) for p in pts for c in p],
    })

# Traffic signals (highway=traffic_signals nodes) inside the box.
signals = []
for n in root.iter("node"):
    if any(t.get("k") == "highway" and t.get("v") == "traffic_signals" for t in n.findall("tag")):
        x, y, _ = proj.fromGeographic(float(n.get("lat")), float(n.get("lon")))
        if A.inside(x, y):
            signals.extend([round(x, 2), round(y, 2)])

# Grade separation (same rules as build_slice.py): which roads run sunk in the 7th Avenue cut, and
# the cut itself, so Unity can put lanes on the right level and keep footways out of the cut.
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import grade_sep as GS  # noqa: E402
gs = GS.compute(OSM, proj, lambda x, y: A.inside(x, y, 50))
sunk_ids = {wid for wid, w in gs["ways"].items() if max(w["depth"]) > 0.05}
for r in roads:
    r["sunk"] = r["id"].split("_")[0] in sunk_ids
cuts = []
for wid in sorted(sunk_ids):
    w = gs["ways"][wid]
    cuts.append({"id": wid, "hw": w["width"] / 2,
                 "xy": [round(c, 2) for p in w["pts"] for c in p], "d": [round(d, 2) for d in w["depth"]]})
crossings = [round(c, 2) for (x, y, _, _) in gs["crossings"] for c in (x, y)]
crossing_upper = [gs["ways"][up]["highway"] for (_, _, _, up) in gs["crossings"]]   # e.g. busway = Metro track

os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, "w", encoding="utf-8") as fh:
    json.dump({"origin": {"lat": LAT, "lon": LON}, "cells": [v for rc in sorted(A.CELLS) for v in rc],
               "landmarks": [{"prefab": m["prefab"], "x": m["x"], "y": m["y"]} for m in A.LANDMARKS],
               "note": "x = east, y = north (Blender metres). In Unity: X = x, Z = y.",
               "attribution": "Map data (c) OpenStreetMap contributors, ODbL.",
               "roads": roads, "parking": parking, "signals": signals,
               "cuts": cuts, "cutCrossings": crossings, "cutCrossingUpper": crossing_upper,
               "cutEdge": 1.0, "cutSlope": 6.0}, fh, separators=(",", ":"))
sys.stdout.write("CUTS %d sunk roads, %d sunk polylines in roads, %d crossings\n" % (len(cuts), sum(1 for r in roads if r["sunk"]), len(gs["crossings"])))
sys.stdout.write("SIGNALS %d inside the box\n" % (len(signals) // 2))
sys.stdout.write("PARKING %d areas, named: %s\n" % (len(parking), ", ".join(p["name"] for p in parking if p["name"])))
named = sorted({r["name"] for r in roads if r["name"]})
sys.stdout.write("ROADS %d polylines, %d named: %s\n" % (len(roads), len(named), ", ".join(named[:25])))
jinnah = [r for r in roads if "Jinnah Avenue" in r["name"]]
sys.stdout.write("JINNAH %d parts, first pts %s\n" % (len(jinnah), jinnah[0]["points"][:3] if jinnah else None))
sys.stdout.flush()
