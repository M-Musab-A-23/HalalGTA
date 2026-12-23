"""Give elevated OSM structures clearance above the ground, in place, before the Blosm import.

    python -I Tools/map/fix_elevated.py Blender/Map/Source/slice_F6_F7_BlueArea.osm

Buildings tagged layer >= 1 (e.g. the elevated Metro Bus Terminal over 7th Avenue) and
building=roof canopies stand on pillars over roads. Without min_height, Blosm extrudes them from
the ground, which put a solid block across 7th Avenue that cars drove into. This adds
min_height (5.5 m clearance for layer >= 1, a canopy for roofs) when OSM does not already give
one, and raises height so the structure keeps a sensible thickness. Running it again changes
nothing (idempotent).
"""
import sys
import xml.etree.ElementTree as ET

CLEARANCE = 5.5


def num(v, default=None):
    try:
        return float(str(v).split()[0].replace("m", ""))
    except (TypeError, ValueError, IndexError):
        return default


def main(path):
    tree = ET.parse(path)
    root = tree.getroot()
    changed = []
    for w in root.iter("way"):
        tags = {t.get("k"): t for t in w.findall("tag")}
        if "building" not in tags or "min_height" in tags or "building:min_level" in tags:
            continue
        layer = num(tags["layer"].get("v"), 0) if "layer" in tags else 0
        kind = tags["building"].get("v")
        if layer < 1 and kind != "roof":
            continue
        height = num(tags["height"].get("v")) if "height" in tags else None
        if kind == "roof":
            min_h = max(3.5, (height or 5.0) - 0.8)
        else:
            min_h = CLEARANCE * max(1.0, layer)
        new_h = max(height or 0.0, min_h + (1.0 if kind == "roof" else 6.0))
        ET.SubElement(w, "tag", k="min_height", v="%.1f" % min_h)
        if "height" in tags:
            tags["height"].set("v", "%.1f" % new_h)
        else:
            ET.SubElement(w, "tag", k="height", v="%.1f" % new_h)
        name = tags["name"].get("v") if "name" in tags else ""
        changed.append("%s %s layer=%g -> min_height %.1f, height %.1f %s" % (w.get("id"), kind, layer, min_h, new_h, name))
    if changed:
        tree.write(path, encoding="utf-8", xml_declaration=True)
    sys.stdout.write("ELEVATED %d structures lifted\n" % len(changed))
    for c in changed:
        sys.stdout.write("  " + c + "\n")


if __name__ == "__main__":
    main(sys.argv[1])
