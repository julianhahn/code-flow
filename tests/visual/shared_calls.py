"""Regression for repeated call captions in the invoice deductions map."""
import ctypes as ct
import json
from pathlib import Path
import subprocess
import sys

from PIL import Image
from return_lanes import STORIES

case = json.loads((STORIES / "call-lanes.fixture.json").read_text())
output = Path(sys.argv[1])
output.mkdir(parents=True, exist_ok=False)
dll = ct.WinDLL(str(Path(sys.argv[2]).resolve()))
user = ct.windll.user32
user.CreateWindowExW.restype = ct.c_void_p
window = ct.c_void_p(user.CreateWindowExW(0, "STATIC", "", 0x80000000, 0, 0, 920, 510, None, None, None, None))
failures = []
try:
    assert window and dll.cf_map_attach(window)
    top = case["targetTop"]
    assert dll.cf_map_add_card(window, 0, ct.c_float(20), ct.c_float(top), case["caption"],
                               "deductions.ts", "Choose the deduction name.", 0, 0, -1)
    for i, title in enumerate(case["callers"]):
        same = i == len(case["callers"]) - 1
        x = 20 + (2 if same else i) * 462
        steps = "Call the shared formatter." + "\nDisplay the deduction." * (i % 4)
        assert dll.cf_map_add_card(window, i+1, ct.c_float(x), ct.c_float(top if same else 20),
                                   title, "Invoice.tsx", steps, 0, 0, -1)
        dll.cf_map_route(window, i+1, 0, 0, 0, case["caption"])
    dll.cf_map_space_columns(window)
    for dark in (0, 1):
        dll.cf_map_theme(window, dark)
        for i in range(16):
            z = (100-i)/100
            dll.cf_map_reset_camera(window, ct.c_float(z))
            path = output / f"{dark}-{i:02}.bmp"
            assert dll.cf_map_capture(window, str(path))
            with Image.open(path) as image:
                # The shared rail spans this gap. Text occupies only the row below it.
                def ink(x, y):
                    r, g, b = image.getpixel((x, y))[:3]
                    return b-r > 48
                rows = [sum(ink(x, y) for x in range(round(221*z), round(385*z)))
                        for y in range(round(130*z), round(top*z)-1)]
                if not (1 <= sum(n > 130*z for n in rows) <= 3
                        and max(rows[:-round(32*z)]) < 6
                        and sum(n > 7 for n in rows[-round(23*z):]) >= 5):
                    failures.append(path.name)
        subprocess.run(["ffmpeg", "-v", "error", "-framerate", "5", "-i", str(output / f"{dark}-%02d.bmp"),
                        "-pix_fmt", "yuv420p", str(output / f"{dark}.mp4")], check=True)
finally:
    user.DestroyWindow(window)
assert not failures, failures
