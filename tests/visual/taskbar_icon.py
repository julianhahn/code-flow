"""Compare an isolated Windows taskbar button capture with the Storybook tile."""
import argparse
from PIL import Image, ImageChops, ImageStat


def check(reference, button):
    # Allow Windows to place the 24px icon slightly off center. Compare against
    # the actual shell pixels, independent of titlebar and executable resources.
    with Image.open(reference) as tile, Image.open(button) as frame:
        expected = tile.convert("RGB").crop((12, 12, 36, 36))
        actual = frame.convert("RGB")
        if tile.size != (48, 48) or not (32 <= actual.width <= 64 and actual.height == 48):
            raise ValueError("Expected the 100% taskbar button crop and 48px story")
        errors = []
        for x in range(actual.width // 2 - 17, actual.width // 2 - 6):
            for y in range(7, 18):
                crop = actual.crop((x, y, x + 24, y + 24))
                diff = ImageChops.difference(expected, crop)
                errors.append(sum(ImageStat.Stat(diff).mean) / 3)
        print(f"Taskbar mean channel difference: {min(errors):.1f}")
        if min(errors) > 30:
            raise SystemExit("Running taskbar icon differs from the Code Flow artwork")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference")
    parser.add_argument("button")
    args = parser.parse_args()
    check(args.reference, args.button)
