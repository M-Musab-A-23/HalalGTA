"""Writes car_rawal18.py from car_shaheen16.py with checked replacements (each must match once).

    python -I Tools/vehicles/derive_rawal18.py
"""
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
src = open(os.path.join(HERE, "car_shaheen16.py"), encoding="utf-8").read()

R = [
    ('"""Kohsar Shaheen 1.6: fictional three-box family sedan.\n\nProportions of the popular C-segment sedans on Pakistani roads: 4.63 m long,\n1.78 m wide, 1.435 m tall, 2.70 m wheelbase, 205/55 R16 alloys, right-hand drive.\nRun inside Blender: exec(open(r"D:/HalalGTA/Tools/vehicles/car_shaheen16.py").read())',
     '"""Kohsar Rawal 1.8: fictional sporty C-segment sedan (V4).\n\nLonger, lower and wider than the Shaheen: 4.66 m long, 1.80 m wide, 1.415 m tall,\n2.70 m wheelbase, fastback-style roofline, 215/50 R17 five-spoke alloys, right-hand drive.\nDerived from car_shaheen16.py by derive_rawal18.py.\nRun: blender -b --python Tools/vehicles/car_rawal18.py'),
    ('NAME = "Shaheen16"', 'NAME = "Rawal18"'),
    ('paint = vkit_materials.car_paint("Paint Shaheen graphite", (0.075, 0.08, 0.088), metallic=0.75)',
     'paint = vkit_materials.car_paint("Paint Rawal crimson", (0.40, 0.025, 0.045), metallic=0.65)'),
    # lower body: a little longer, wider and lower, with a longer, lower nose
    ('lower = [dict(y=-2.315, hw=0.70, zb=0.43, zt=0.93), dict(y=-2.27, hw=0.82, zb=0.34, zt=1.0),\n         dict(y=-2.10, hw=0.88, zb=0.29, zt=1.03), dict(y=-1.30, hw=0.89, zb=0.27, zt=1.02),\n         dict(y=0.95, hw=0.89, zb=0.27, zt=0.975), dict(y=1.12, hw=0.89, zb=0.27, zt=0.935),\n         dict(y=1.95, hw=0.87, zb=0.29, zt=0.86), dict(y=2.20, hw=0.80, zb=0.34, zt=0.78),\n         dict(y=2.315, hw=0.62, zb=0.43, zt=0.70)]',
     'lower = [dict(y=-2.33, hw=0.70, zb=0.42, zt=0.90), dict(y=-2.28, hw=0.83, zb=0.33, zt=0.98),\n         dict(y=-2.10, hw=0.895, zb=0.28, zt=1.00), dict(y=-1.30, hw=0.90, zb=0.26, zt=0.99),\n         dict(y=0.95, hw=0.90, zb=0.26, zt=0.95), dict(y=1.15, hw=0.90, zb=0.26, zt=0.91),\n         dict(y=1.98, hw=0.88, zb=0.28, zt=0.82), dict(y=2.22, hw=0.81, zb=0.33, zt=0.74),\n         dict(y=2.33, hw=0.62, zb=0.42, zt=0.66)]'),
    # cabin: lower roof, raked screen, long sloping rear window onto a short deck
    ('BELT = 0.975', 'BELT = 0.95'),
    ('cabin_ctl = [dict(y=-1.72, hw=0.80, zb=1.0, zt=1.015), dict(y=-1.25, hw=0.82, zb=0.99, zt=1.38),\n             dict(y=-0.90, hw=0.83, zb=0.99, zt=1.43), dict(y=0.0, hw=0.84, zb=0.975, zt=1.445),\n             dict(y=0.25, hw=0.84, zb=0.97, zt=1.43), dict(y=1.05, hw=0.83, zb=0.95, zt=1.0),\n             dict(y=1.12, hw=0.82, zb=0.95, zt=0.955)]',
     'cabin_ctl = [dict(y=-1.86, hw=0.80, zb=0.98, zt=0.995), dict(y=-1.40, hw=0.82, zb=0.97, zt=1.26),\n             dict(y=-0.80, hw=0.835, zb=0.965, zt=1.395), dict(y=0.0, hw=0.845, zb=0.95, zt=1.415),\n             dict(y=0.30, hw=0.845, zb=0.945, zt=1.40), dict(y=1.12, hw=0.83, zb=0.925, zt=0.975),\n             dict(y=1.19, hw=0.82, zb=0.925, zt=0.93)]'),
    ('return 1 if abs(c.x) < hw - 0.09 and 0.33 < c.y < 1.02 else None', 'return 1 if abs(c.x) < hw - 0.09 and 0.38 < c.y < 1.09 else None'),
    ('return 1 if abs(c.x) < hw - 0.12 and -1.64 < c.y < -0.98 else None', 'return 1 if abs(c.x) < hw - 0.12 and -1.78 < c.y < -0.88 else None'),
    ('front = -0.26 < c.y < 0.95', 'front = -0.22 < c.y < 1.0'),
    ('rear = -1.08 < c.y < -0.36', 'rear = -1.20 < c.y < -0.32'),
    # wheels
    ('tyre_w, aspect, rim_in = 205, 55, 16', 'tyre_w, aspect, rim_in = 215, 50, 17'),
    ('AXLE_F, AXLE_R, TRACK = 1.385, -1.315, 0.765', 'AXLE_F, AXLE_R, TRACK = 1.40, -1.30, 0.775'),
    ('P.wheel_assembly(f"Wheel_{tag}{side}", col, mats, tyre_w, aspect, rim_in, 6.5, "alloy10")',
     'P.wheel_assembly(f"Wheel_{tag}{side}", col, mats, tyre_w, aspect, rim_in, 7.0, "alloy5")'),
    ('B.cut_arches(body, [AXLE_F, AXLE_R], 0.89, 0.355, ro + 0.03,', 'B.cut_arches(body, [AXLE_F, AXLE_R], 0.90, 0.37, ro + 0.03,'),
    # same flush headlamps, a little wider and lower
    ('x, lw, lh, lz = sx * 0.50, 0.37, 0.08, 0.72', 'x, lw, lh, lz = sx * 0.52, 0.42, 0.08, 0.705'),
    ('gy = surf.end_y(0, 0.72) or 2.28', 'gy = surf.end_y(0, 0.68) or 2.30'),
    ('rbox("Grille", (0, gy - 0.01, 0.72), (0.62, 0.04, 0.07), mats["trim_gloss"], 0.025)',
     'rbox("Grille", (0, gy - 0.01, 0.68), (0.56, 0.04, 0.06), mats["trim_gloss"], 0.025)'),
    ('rbox("GrilleChrome", (0, gy + 0.008, 0.755), (0.64, 0.01, 0.014), mats["chrome"], 0.005, 2)',
     'rbox("GrilleChrome", (0, gy + 0.008, 0.71), (0.58, 0.01, 0.012), mats["chrome"], 0.005, 2)'),
    ('rbox("Badge", (0, gy + 0.014, 0.72), (0.11, 0.008, 0.06), mats["chrome"], 0.02)',
     'rbox("Badge", (0, gy + 0.014, 0.68), (0.10, 0.008, 0.05), mats["chrome"], 0.02)'),
    ('text="ICT 7016")\npf.location = (0, 2.385, 0.56)', 'text="ICT 1188")\npf.location = (0, 2.40, 0.54)'),
    ('pr = P.number_plate("PlateRear", col, mats, text="ICT 7016")', 'pr = P.number_plate("PlateRear", col, mats, text="ICT 1188")'),
]

out = src
for old, new in R:
    n = out.count(old)
    if n != 1:
        sys.exit("replacement matched %d times: %r" % (n, old[:70]))
    out = out.replace(old, new)
with open(os.path.join(HERE, "car_rawal18.py"), "w", encoding="utf-8", newline="\n") as fh:
    fh.write(out)
print("WROTE car_rawal18.py with %d replacements" % len(R))
