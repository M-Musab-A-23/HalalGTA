"""Verification renders of the processed slice (Workbench, fast).

    blender -b Blender/Map/IslamabadSlice.blend --python Tools/map/render_check.py
Writes Verification/Map/slice_top.png (orthographic, north up) and slice_oblique.png.
"""
import math
import os

import bpy
from mathutils import Vector

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(REPO, "Verification", "Map")
os.makedirs(OUT, exist_ok=True)

COLORS = {
    "Map ground": (0.55, 0.50, 0.40, 1), "Map grass": (0.30, 0.50, 0.22, 1),
    "Map water": (0.20, 0.40, 0.70, 1), "Map paving": (0.75, 0.72, 0.66, 1),
    "Map asphalt": (0.12, 0.12, 0.13, 1), "Map facade": (0.86, 0.82, 0.74, 1),
    "Map roof": (0.62, 0.36, 0.30, 1),
}
for name, col in COLORS.items():
    m = bpy.data.materials.get(name)
    if m:
        m.diffuse_color = col

scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "MATERIAL"
scene.display.shading.show_shadows = True
scene.display.shading.show_cavity = True
scene.render.resolution_x = scene.render.resolution_y = 1600
scene.render.film_transparent = False

cam_data = bpy.data.cameras.new("CheckCam")
cam = bpy.data.objects.new("CheckCam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam


def shoot(path, loc, look_at, ortho=None):
    cam.location = Vector(loc)
    d = Vector(look_at) - cam.location
    cam.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()
    if ortho:
        cam_data.type = "ORTHO"
        cam_data.ortho_scale = ortho
    else:
        cam_data.type = "PERSP"
        cam_data.lens = 28
    cam_data.clip_end = 10000
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("RENDERED", path)


shoot(os.path.join(OUT, "slice_top.png"), (0, 0, 1500), (0, 0.001, 0), ortho=2100)
shoot(os.path.join(OUT, "slice_oblique.png"), (-900, -1300, 650), (150, 100, 40))
