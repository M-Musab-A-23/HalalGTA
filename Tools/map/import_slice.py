"""Import the Islamabad OSM slice with Blosm (Blender 5.3, background mode).

Blosm lives in the user extensions, so do not use --factory-startup:
    blender -b --python Tools/map/import_slice.py -- [--out Blender/Map/IslamabadSlice_raw.blend]

Output: a .blend with Blosm's buildings / roads / areas, in metres, origin at the box centre
(transverse Mercator, +Y north). Prints a summary line per object.
"""
import os
import sys
import time

import bpy

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import area as A  # noqa: E402
from bl_ext.user_default.blosm.util.transverse_mercator import TransverseMercator  # noqa: E402

OSM = os.path.join(REPO, "Blender", "Map", "Source", A.SOURCE)
_p = TransverseMercator(lat=A.LAT, lon=A.LON)
_s, _w = _p.toGeographic(A.MIN_X, A.MIN_Y)[:2]
_n, _e = _p.toGeographic(A.MAX_X, A.MAX_Y)[:2]
BOX = dict(minLat=_s, minLon=_w, maxLat=_n, maxLon=_e)

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
out = os.path.join(REPO, "Blender", "Map", "IslamabadSlice_raw.blend")
if "--out" in argv:
    out = os.path.abspath(argv[argv.index("--out") + 1])

if "bl_ext.user_default.blosm" not in bpy.context.preferences.addons:
    sys.exit("Blosm extension is not enabled")

# Blosm wants a scratch data directory; keep it outside the repo. Set for this run only.
DATA_DIR = os.environ.get("BLOSM_DATA_DIR", r"D:\HalalGTA-setup\blosm_data")
os.makedirs(DATA_DIR, exist_ok=True)
bpy.context.preferences.addons["bl_ext.user_default.blosm"].preferences.dataDir = DATA_DIR

# Empty scene.
bpy.ops.wm.read_homefile(use_empty=True)
scene = bpy.context.scene

# The origin stays at the centre of the first slice, so everything placed so far keeps its position.
scene["lat"], scene["lon"] = A.LAT, A.LON
s = scene.blosm
for k, v in BOX.items():
    setattr(s, k, v)

# 1) Terrain: SRTM 1 arc-second (~30 m) from the public AWS elevation tiles. Needs --online-mode.
s.dataType = "terrain"
s.terrainResolution = "1"
s.terrainPrimitiveType = "quad"
s.terrainReductionRatio = "1"
before = set(scene.objects)
t = time.time()
print("TERRAIN result", bpy.ops.blosm.import_data(), "in %.1f s" % (time.time() - t))
terrain = next((o for o in scene.objects if o not in before and o.type == "MESH"), None)
if terrain is None:
    sys.exit("terrain import produced no mesh (run Blender with --online-mode)")
terrain.name = "Terrain"
s.terrainObject = terrain.name

# 2) OSM on top of the terrain.
s.dataType = "osm"
s.osmSource = "file"
s.osmFilepath = OSM
s.coordinatesAsFilter = False
s.mode = "3Dsimple"
s.importForExport = True
s.buildings = True
s.highways = True
s.water = True
s.forests = True
s.vegetation = True
s.railways = False
s.singleObject = True
s.relativeToInitialImport = True
s.defaultRoofShape = "flat"
s.levelHeight = 3.2          # Islamabad commercial floors run a bit taller than 3 m
s.loadMissingMembers = False  # offline: the extract is already complete
s.subdivide = True            # split road segments so they follow the terrain
s.subdivisionSize = 10.0
s.progressiveImport = False   # progressive import needs an interactive window

t = time.time()
res = bpy.ops.blosm.import_data()
print("IMPORT result", res, "in %.1f s" % (time.time() - t))

tris = 0
for ob in scene.objects:
    n = 0
    if ob.type == "MESH":
        me = ob.data
        me.calc_loop_triangles()
        n = len(me.loop_triangles)
        tris += n
    dims = tuple(round(d) for d in ob.dimensions)
    print("OBJ %-30s %-6s tris=%-7d dims=%s mats=%d loc=%s" % (
        ob.name, ob.type, n, dims, len(getattr(ob.data, "materials", []) or []),
        tuple(round(c) for c in ob.location)))
print("TOTAL tris", tris, "objects", len(scene.objects))
for k in ("lat", "lon"):
    if k in scene:
        print("SCENE", k, scene[k])

os.makedirs(os.path.dirname(out), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=out, compress=True)
print("SAVED", out)
