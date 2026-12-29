"""The letters and digits of the number plates, one sheet for all vehicles (VehiclePlate.cs):
8 columns x 5 rows, A-Z then 0-9, dark on see-through.

    python Tools/signs/plate_font.py
"""
import os

from PIL import Image

import sheet

CHARS = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"
COLS, ROWS, W, H = 8, 5, 64, 96
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "Assets", "Art", "Signs", "PlateFont.png")

cells = "".join("<div>%s</div>" % c for c in CHARS)
style = ("body{background:#fff;display:grid;grid-template-columns:repeat(%d,%dpx);grid-auto-rows:%dpx}"
         "div{font:700 92px Latin;color:#000;text-align:center;line-height:%dpx;transform:scaleX(.72)}" % (COLS, W, H, H))
out = os.path.abspath(OUT)
sheet.picture(cells, style, COLS * W, ROWS * H + 200, out)       # (the window is a little taller than the page it shows)
ink = Image.open(out).convert("L").crop((0, 0, COLS * W, ROWS * H)).point(lambda v: 255 - v)
img = Image.merge("RGBA", (ink.point(lambda v: 18), ink.point(lambda v: 20), ink.point(lambda v: 26), ink))
img.save(out, optimize=True)
print("PLATE FONT", img.size, os.path.getsize(out), "bytes")
