"""Exercise shared-return captions independently of whole-window pixel drift."""
import argparse
import ctypes as ct
import hashlib
import json
import os
import shutil
import subprocess
import platform
from pathlib import Path

from PIL import Image, ImageColor

STORIES = Path(__file__).resolve().parents[2] / "desktop/storybook"
CASE = json.loads((STORIES / "return-lanes.fixture.json").read_text())
TOKENS = json.loads((STORIES / "tokens.json").read_text())
SIZE = CASE["width"], CASE["height"]


def render(dll, directory, dark):
    # Isolated test surface. Never attach to a user's review or touch its state.
    user = ct.windll.user32
    user.CreateWindowExW.restype = ct.c_void_p
    handle = user.CreateWindowExW(0, "STATIC", "", 0x80000000, 0, 0, *SIZE, None, None, None, None)
    if not handle:
        raise ct.WinError()
    window = ct.c_void_p(handle)
    try:
        if not dll.cf_map_attach(window):
            raise RuntimeError("Unable to initialize the Windows renderer")
        dll.cf_map_theme(window, dark)
        for i, card in enumerate(CASE["cards"]):
            if not dll.cf_map_add_card(window, i, ct.c_float(20), ct.c_float(CASE["tops"][i]),
                                       card["title"], card["path"], "\n".join(card["steps"]), 0, i == 0, 0):
                raise RuntimeError(f"Unable to create card {i}")
            if i:
                dll.cf_map_route(window, i, 0, 1, -1, card["caption"])
        for n in range(16):
            path = directory / f"{n:02}.bmp"
            dll.cf_map_reset_camera(window, ct.c_float((100 - n) / 100))
            if not dll.cf_map_capture(window, str(path)):
                raise RuntimeError(f"Missing GPU capture at {100 - n}%")
    finally:
        user.DestroyWindow(window)


def measure(image, dark, zoom):
    if image.size != SIZE:
        raise ValueError(f"Wrong viewport {image.size}, expected {SIZE}")
    # Exclude the card and thin vertical wires. Count separated rows of text ink.
    x = 20 + TOKENS["cardWidth"]
    region = image.crop(tuple(round(v * zoom) for v in (x + 46, 10, SIZE[0], CASE["tops"][1])))
    ink = ImageColor.getrgb((TOKENS["dark"] if dark else TOKENS)["returnEdge"])
    def bands(area, vertical, threshold, join, minimum):
        if vertical:
            area = area.transpose(Image.Transpose.TRANSPOSE)
        groups = []
        for y in range(area.height):
            count = sum(max(abs(a - b) for a, b in zip(area.getpixel((col, y)), ink)) < 65
                        for col in range(area.width))
            if count >= threshold:
                if not groups or y > groups[-1][1] + join:
                    groups.append([y, y])
                groups[-1][1] = y
        return [r for r in groups if r[1] - r[0] >= minimum]

    # Sample where all three rails run in parallel, and at the caller boundary.
    def strip(left, top, right, bottom):
        return image.crop(tuple(round(v * zoom) for v in (x + left, top, x + right, bottom)))

    return region, {
        "captions": bands(region, False, 8, 3, 3),
        "rails": bands(strip(3, 166, 46, 225), True, 8, 1, 0),
        "ports": bands(strip(1, 10, 10, 166), False, 2, 3, 1),
    }


def valid(metrics, expected):
    return all(len(rows) == expected and all(b[0] - a[1] >= 5 for a, b in zip(rows, rows[1:]))
               for rows in metrics.values())


def rebuild(destination):
    npm = shutil.which("npm.cmd" if os.name == "nt" else "npm")
    if not npm:
        raise RuntimeError("Install Node.js and the Storybook dependencies first")
    env = dict(os.environ, CODE_FLOW_STORY_FILTER="--return-lanes", STORYBOOK_DISABLE_TELEMETRY="1")
    subprocess.run([npm, "run", "build"], cwd=STORIES, env=env, check=True)
    subprocess.run(["node", "capture.mjs", str(destination.resolve())], cwd=STORIES, env=env, check=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--storybook", type=Path, help="Reuse an existing reference capture directory")
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--dll", type=Path)
    source.add_argument("--native", type=Path, help="Replay previously captured frames on any platform")
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=False)
    reference = args.storybook or args.output / "storybook"
    if not args.storybook:
        rebuild(reference)
    dll = ct.WinDLL(str(args.dll.resolve())) if args.dll else None
    results = {}
    expected = len(CASE["cards"]) - 1
    for theme in ("light", "dark"):
        dark = theme == "dark"
        frames = (args.native or args.output) / theme
        if dll:
            frames.mkdir()
            render(dll, frames, dark)
        for n in range(16):
            zoom = (100 - n) / 100
            key = f"{theme}-{100 - n}"
            with Image.open(frames / f"{n:02}.bmp") as image:
                native = image.convert("RGB")
            crop, metrics = measure(native, dark, zoom)
            passed = valid(metrics, expected)
            result = {"native": metrics}
            if n in (0, 15):
                name = "return-lanes" + ("-default" if n else "") + ("-dark" if dark else "")
                with Image.open(reference / f"code-flow-review--{name}.png") as image:
                    story = image.convert("RGB")
                detail, result["reference"] = measure(story, dark, zoom)
                passed = passed and valid(result["reference"], expected)
                detail.save(args.output / f"{key}-reference-detail.png")
                comparison = Image.new("RGB", (SIZE[0] * 2, SIZE[1]))
                comparison.paste(story)
                comparison.paste(native, (SIZE[0], 0))
                comparison.save(args.output / f"{key}-comparison.png")
            if not passed or n in (0, 15):
                crop.save(args.output / f"{key}-native-detail.png")
            results[key] = dict(result, passed=passed, expected=expected)
        subprocess.run(["ffmpeg", "-v", "error", "-framerate", "5", "-i", str(frames / "%02d.bmp"),
                        "-frames:v", "16", "-c:v", "libx264", "-pix_fmt", "yuv420p",
                        str(args.output / f"{theme}.mp4")], check=True)

    digest = hashlib.sha256(args.dll.read_bytes()).hexdigest() if dll else None
    report = {"cases": results, "dll_sha256": digest, "platform": platform.platform(),
              "mode": "capture" if dll else "replay"}
    (args.output / "report.json").write_text(json.dumps(report, indent=2))
    failures = [key for key, result in results.items() if not result["passed"]]
    print(f"{len(failures)}/{len(results)} failed. Evidence in {args.output}")
    if failures:
        raise SystemExit("Missing or overlapping captions, rails or ports: " + ", ".join(failures))


if __name__ == "__main__":
    main()
