"""Name boards of the neighbourhood masjids, Urdu over English: one sheet, 2 columns x 5 rows of 512 x 102,
in the order of Assets/Art/Landmarks/Masjids/masjids.json.

    python Tools/signs/masjid_signs.py
"""
import json
import os

from PIL import Image

import sheet

COLS, ROWS, W, H = 2, 5, 512, 102
ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..")
OUT = os.path.abspath(os.path.join(ROOT, "Assets", "Art", "Signs", "MasjidSigns.png"))

with open(os.path.join(ROOT, "Assets", "Art", "Landmarks", "Masjids", "masjids.json"), encoding="utf-8") as fh:
    names = [(m["name"], m["urdu"]) for m in json.load(fh)["masjids"]]
assert len(names) == COLS * ROWS
cells = "".join("<div><p dir='rtl' lang='ur'>%s</p><i>%s</i></div>" % (ur, en) for en, ur in names)
style = ("body{background:#0d4a2c;display:grid;grid-template-columns:repeat(%d,%dpx);grid-auto-rows:%dpx}"
         "div{height:%dpx;overflow:hidden;color:#f6ecc8;text-align:center;background:#0d4a2c;box-shadow:inset 0 0 0 4px #0d4a2c,inset 0 0 0 7px #d9b65a}"
         "p{font:700 42px/58px Urdu;padding-top:4px;height:58px;white-space:nowrap}"
         "i{display:block;font:600 27px/34px Latin;font-style:normal;white-space:nowrap}" % (COLS, W, H, H))
sheet.picture(cells, style, COLS * W, ROWS * H + 200, OUT)
Image.open(OUT).convert("RGB").crop((0, 0, COLS * W, ROWS * H)).resize((1024, 512), Image.LANCZOS).save(OUT, optimize=True)
print("MASJID SIGNS", os.path.getsize(OUT), "bytes")
