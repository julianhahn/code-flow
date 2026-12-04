"""Compare the Windows render fixture against its Storybook components."""
from pathlib import Path
import sys

from PIL import Image, ImageChops, ImageDraw

CARDS = {
    "selected-map-card": 0.125,
    "selected-map-card-dark": 0.125,
    "approved-map-card": 0.08,
    "connected-map": 0.08,
    "zoomed-out-map": 0.08,
    "diff": 0.10,
    "diff-selection": 0.10,
}


def compare(storybook, native, output):
    output.mkdir(parents=True, exist_ok=True)
    failed = []
    for name, limit in CARDS.items():
        html = Image.open(storybook / f"code-flow-review--{name}.png").convert("RGB")
        win = Image.open(native / f"{name}.bmp").convert("RGB")
        if html.size != win.size:
            failed.append(f"{name} size differs: {html.size} vs {win.size}")
            continue
        diff = ImageChops.difference(html, win)
        pixels = diff.tobytes()
        maximums = (max(r, g, b) for r, g, b in zip(pixels[::3], pixels[1::3], pixels[2::3]))
        fraction = sum(value > 24 for value in maximums) / (html.width * html.height)
        # Chromium and DirectWrite rasterize text and rounded corners differently.
        # The threshold allows those small differences and catches missing styles
        # and rows, as well as shifts or recoloring on the scale of a header.
        print(f"{name}: {fraction:.1%} of pixels differed by more than 24/255")
        if fraction > limit:
            failed.append(f"{name}: {fraction:.1%} exceeds {limit:.1%}")
        sheet = Image.new("RGB", (html.width * 3, html.height + 26), "#eef1f5")
        labels = ImageDraw.Draw(sheet)
        for column, (title, shot) in enumerate(
            [("Storybook", html), ("Windows renderer", win), ("Difference", diff)]
        ):
            left = column * html.width
            labels.text((left + 10, 7), title, fill="#192534")
            sheet.paste(shot, (left, 26))
        sheet.save(output / f"{name}-comparison.png")
    if failed:
        raise SystemExit("\n".join(failed))


if __name__ == "__main__":
    compare(*(Path(part) for part in sys.argv[1:]))
