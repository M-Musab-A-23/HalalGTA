"""Draws an HTML page into a picture with a headless browser: the simplest way to get lettering with
proper shaping (Urdu is joined and runs right to left). Used by plate_font.py and shop_signs.py.

Fonts: Inter and Noto Sans Arabic (SIL Open Font License), as they come with Blender.
"""
import glob
import os
import pathlib
import subprocess
import tempfile

BROWSERS = [r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
            r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
            r"C:\Program Files\Google\Chrome\Application\chrome.exe"]


def font(start):
    found = sorted(glob.glob(r"C:\Program Files\Blender Foundation\Blender *\*\datafiles\fonts\%s*.woff2" % start))
    if not found:
        raise SystemExit("font %s not found (it comes with Blender)" % start)
    return pathlib.Path(found[-1]).as_uri()


def faces():
    return ("@font-face{font-family:Latin;src:url('%s');font-weight:100 900}"
            "@font-face{font-family:Urdu;src:url('%s');font-weight:100 900}" % (font("Inter"), font("NotoSansArabic")))


def picture(body, style, width, height, out):
    """Renders the page at exactly width x height pixels."""
    browser = next((b for b in BROWSERS if os.path.exists(b)), None)
    if not browser:
        raise SystemExit("no Chromium browser found")
    html = ("<!doctype html><meta charset='utf-8'><style>%s*{margin:0;padding:0;box-sizing:border-box}"
            "html,body{width:%dpx;height:%dpx;overflow:hidden}%s</style>%s" % (faces(), width, height, style, body))
    with tempfile.TemporaryDirectory() as d:
        page = os.path.join(d, "page.html")
        with open(page, "w", encoding="utf-8") as fh:
            fh.write(html)
        subprocess.run([browser, "--headless=new", "--disable-gpu", "--hide-scrollbars", "--force-device-scale-factor=1",
                        "--allow-file-access-from-files", "--user-data-dir=" + os.path.join(d, "p"), "--virtual-time-budget=4000",
                        "--window-size=%d,%d" % (width, height), "--screenshot=" + out, pathlib.Path(page).as_uri()],
                       check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=120)
