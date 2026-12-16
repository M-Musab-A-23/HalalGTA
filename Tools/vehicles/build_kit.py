"""Build the shared vehicle kit showcase, save it and export it for Unity.

Run inside Blender:  exec(open(r"D:/HalalGTA/Tools/vehicles/build_kit.py").read())
"""
import importlib
import math
import os
import sys
import bpy

ROOT = r"D:/HalalGTA"
sys.path.insert(0, os.path.join(ROOT, "Tools", "vehicles"))
import vkit_materials, vkit_parts, vkit_stage
for m in (vkit_materials, vkit_parts, vkit_stage):
    importlib.reload(m)
P = vkit_parts

vkit_stage.clear_scene()
mats = vkit_materials.library()
paint = vkit_materials.car_paint("Paint showcase silver", (0.55, 0.57, 0.6))
col = bpy.data.collections.new("VehicleKit")
bpy.context.scene.collection.children.link(col)

layout = [("Wheel_alloy5_15", dict(width_mm=195, aspect=65, rim_in=15, rim_width_in=6, style="alloy5")),
          ("Wheel_alloy10_17", dict(width_mm=225, aspect=60, rim_in=17, rim_width_in=7, style="alloy10")),
          ("Wheel_steel_13", dict(width_mm=145, aspect=70, rim_in=13, rim_width_in=4.5, style="steel"))]
for i, (name, kw) in enumerate(layout):
    w, c, ro = P.wheel_assembly(name, col, mats, **kw)
    for o in (w, c):
        o.location = (0, -1.0 + i * 0.85, ro)
        o.rotation_euler.z = math.radians(-35)

h, hl = P.headlamp("Headlamp", col, mats)
t, tl = P.taillamp("Taillamp", col, mats)
for o in (h, hl):
    o.location = (0.9, -0.9, 0.3)
    o.rotation_euler.z = math.radians(200)
for o in (t, tl):
    o.location = (0.9, -0.3, 0.3)
    o.rotation_euler.z = math.radians(20)
details = [P.side_mirror("Mirror", col, mats, paint), P.number_plate("NumberPlate", col, mats),
           P.door_handle("DoorHandle", col, mats, paint), P.exhaust_tip("ExhaustTip", col, mats),
           P.wiper("Wiper", col, mats)]
for i, o in enumerate(details):
    o.location = (0.95, 0.25 + i * 0.28, 0.12)
    o.rotation_euler.z += math.radians(-60)

vkit_stage.studio(target=(0.4, -0.2, 0.3), distance=3.4)
blend = os.path.join(ROOT, "Blender", "Vehicles", "VehicleKit.blend")
os.makedirs(os.path.dirname(blend), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=blend, copy=True)
vkit_stage.export_fbx(col, os.path.join(ROOT, "Assets", "Art", "Vehicles", "Kit", "VehicleKit.fbx"))
vkit_stage.render(os.path.join(ROOT, "Verification", "Vehicles", "VehicleKit.png"))
result = {"objects": len(col.objects), "tris": vkit_stage.tri_count(col)}
