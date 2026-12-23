"""Which part of Islamabad the map covers, shared by the map tools.

500 m cells (row, col); row 0 / col 0 is the south-west cell of the first 2 x 2 km slice, whose
centre is the origin. The slice (F-6, F-7, Blue Area) has two arms: west to Faisal Masjid and south
to the Pakistan Monument. Cells west or south of the slice have negative numbers.
"""
import math

CHUNK = 500.0
ORIGIN = -1000.0                       # x and y of the south-west corner of cell (0, 0)
SLICE = {(r, c) for r in range(4) for c in range(4)}
WEST = {(r, c) for r in (2, 3, 4) for c in (-4, -3, -2, -1)}
SOUTH = {(r, c) for r in (-4, -3, -2, -1) for c in range(4)}
CELLS = SLICE | WEST | SOUTH

LAT, LON = 33.71952, 73.06534          # origin
MIN_X = ORIGIN + CHUNK * min(c for _, c in CELLS)
MAX_X = ORIGIN + CHUNK * (max(c for _, c in CELLS) + 1)
MIN_Y = ORIGIN + CHUNK * min(r for r, _ in CELLS)
MAX_Y = ORIGIN + CHUNK * (max(r for r, _ in CELLS) + 1)


def cell(x, y):
    """(row, col) of the cell at (x, y), covered or not."""
    return int(math.floor((y - ORIGIN) / CHUNK)), int(math.floor((x - ORIGIN) / CHUNK))


def inside(x, y, margin=0.0):
    """Covered by the map; with a positive margin also up to that far outside it."""
    if margin <= 0.0:
        return cell(x, y) in CELLS
    return any(cell(x + dx, y + dy) in CELLS for dx in (-margin, 0, margin) for dy in (-margin, 0, margin))


def in_slice(x, y):
    return cell(x, y) in SLICE


def name(rc):
    """Chunk_<row>_<col>; negative numbers are written m1, m2 ..."""
    return "Chunk_%s_%s" % tuple("m%d" % -v if v < 0 else "%d" % v for v in rc)

SOURCE = "islamabad_area.osm"          # in Blender/Map/Source

# Landmarks modelled by hand (Tools/landmarks): prefab, place of the model's origin, level pad
# (centre x, y, radius) and the radius in which OSM's own simple building outlines are left out.
LANDMARKS = [
    {"prefab": "FaisalMasjid", "x": -2610.0, "y": 1128.0, "pad": (-2566.0, 1138.6, 125.0), "clear": 85.0},
    {"prefab": "PakistanMonument", "x": 280.0, "y": -2899.0, "pad": (280.0, -2899.0, 36.0), "clear": 40.0},
]

# Earthworks: ground smoothed much more strongly round a big interchange (x, y, full radius, fade to 0,
# sigma), as its slip roads are graded into the hillside there. Srinagar Highway / Expressway:
REGRADE = [(40.0, -2880.0, 260.0, 520.0, 230.0)]
