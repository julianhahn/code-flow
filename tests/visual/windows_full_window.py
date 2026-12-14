"""Capture full native windows in an isolated offline review and compare Storybook."""
import argparse
import hashlib
import json
import os
import subprocess
import sys
from window_capture import window_workspace
from pathlib import Path
from zipfile import ZipFile

from PIL import Image, ImageChops, ImageColor, ImageDraw

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from desktop_service import prepare, seed_diagram
from windows_progressive import capture as capture_progressive
from windows_chat import capture as capture_chat
from windows_source import capture as capture_source


def capture(package, output, storybook):
    with window_workspace("code-flow-full-window-", output) as name:
        workspace = Path(name)
        env = prepare(workspace)
        env["CODE_FLOW_REPO"] = "plancraft/plancraft"
        env["CODE_FLOW_REVIEW_ROOT"] = str(workspace / "plancraft-review")
        with ZipFile(package) as archive:
            for filename in ["code-flow.exe", "code-flow-winforms.exe", "code-flow-map.dll"]:
                member = f"payload/{filename}"
                if member not in archive.namelist():
                    member = "./" + member
                (workspace / filename).write_bytes(archive.read(member))

        def call(*commands):
            host = workspace / "code-flow.exe"
            responses = subprocess.check_output(
                [str(host), "--desktop-service"], env=env, encoding="utf-8",
                input="".join(json.dumps(command) + "\n" for command in commands), timeout=70,
            )
            return [json.loads(line)["ok"] for line in responses.splitlines()]

        call({"op": "open", "branch": "origin/feature/publishing", "base": "origin/main"})
        seed_diagram(workspace)
        call({"op": "resume"}, {"op": "approve", "index": 0, "value": True}, {"op": "select", "index": 0})
        state = workspace / "state" / "code-flow"
        cached, = (state / "review-cache-v1").glob("*/diff.json")
        scope = json.loads(cached.read_text(encoding="utf-8"))["scope"]
        conversation = state / "chats" / hashlib.sha256(scope.encode()).hexdigest()
        conversation.mkdir(parents=True)
        messages = [
            {"role": "user", "text": "What changes when the document is ready?"},
            {"role": "assistant", "text": "**The publish button** appears after the controls open.\n\n| Step | Result |\n| --- | --- |\n| Open | Show the button |"},
        ]
        (conversation / "conversation.jsonl").write_text(
            "".join(json.dumps(message) + "\n" for message in messages), encoding="utf-8")
        resize = os.environ.get("CODE_FLOW_CAPTURE_RESIZE_ONLY")
        modes = (["--capture-presented-resize" if resize == "presented" else "--capture-sidebar-resize"],) if resize else ([], ["--capture-sidebar-wide"])
        for flags in modes:
            subprocess.run(
                [str(workspace / "code-flow-winforms.exe"), "--capture-review", str(output), *flags],
                env=env, check=True, timeout=30,
            )
        if os.environ.get("CODE_FLOW_CAPTURE_RESIZE_ONLY"):
            return
        subprocess.run(
            [str(workspace / "code-flow-winforms.exe"), "--capture-review", str(output)],
            env={**env, "CODE_FLOW_OFFLINE_APPROVAL": "1"}, check=True, timeout=30,
        )
        for name in ("evidence-first", "evidence-advanced", "evidence-undone"):
            assert (output / f"native-{name}.png").exists(), name
        # Windows needs an executable shim. Exercise the real gh entry point with
        # the same pinned fixture metadata used by the GTK screenshot suite.
        source = workspace / "FixtureGitHub.cs"
        source.write_text(
            "using System; using System.IO; static class FixtureGitHub { "
            "static int Main(string[] args) { "
            'if (args.Length < 3 || args[0] != "pr" || args[1] != "view" || args[2] != "42") return 1; '
            'Console.Write(File.ReadAllText(Environment.GetEnvironmentVariable("CODE_FLOW_PR_FIXTURE"))); '
            "return 0; } }",
            encoding="utf-8",
        )
        compiler = Path(os.environ["SystemRoot"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        subprocess.run([str(compiler), "/nologo", f"/out:{workspace / 'gh.exe'}", str(source)],
                       env=env, check=True, timeout=30)
        env["CODE_FLOW_PR_FIXTURE"] = str(workspace / "pr.json")
        # The Rust service runs gh from the review clone. Keep the fixture first
        # on PATH and separate from the user's configured GitHub executable.
        env["PATH"] = str(workspace) + os.pathsep + env["PATH"]
        editor = workspace / "FixtureZed.cs"
        editor.write_text(
            "using System; using System.IO; static class FixtureZed { "
            "static void Main(string[] args) { "
            'File.WriteAllLines(Environment.GetEnvironmentVariable("CODE_FLOW_ZED_RESULT"), args); } }',
            encoding="utf-8",
        )
        subprocess.run([str(compiler), "/nologo", f"/out:{workspace / 'zed.exe'}", str(editor)],
                       env=env, check=True, timeout=30)
        editor_args = workspace / "zed-args.txt"
        env["CODE_FLOW_ZED_RESULT"] = str(editor_args)
        editor_file = "apps/docs-frontend/src/Review.tsx"
        call({"op": "resume"}, {"op": "open-in-zed", "path": editor_file, "line": 2, "column": 4})
        root = Path(env["CODE_FLOW_REVIEW_ROOT"]).resolve()
        expected = [str(root), f"{root / editor_file}:2:4"]
        actual = editor_args.read_text(encoding="utf-8-sig").splitlines()
        assert [arg.removeprefix("\\\\?\\") for arg in actual] == expected, actual

        pr, = call({"op": "open", "pr": 42})
        assert pr["overview"]["state"] == "Open" and pr["overview"]["decision"] == "Approved"
        assert pr["overview"]["checks"] == "Checks: no failures" and pr["overview"]["files"] == 7
        assert pr["overview"]["additions"] == 12 and pr["overview"]["deletions"] == 4
        pr_cache, = [entry for entry in (state / "review-cache-v1").glob("*/diff.json") if entry != cached]
        pr_cache.with_name("view.json").write_bytes(cached.with_name("view.json").read_bytes())
        subprocess.run(
            [str(workspace / "code-flow-winforms.exe"), "--capture-review", str(output), "--capture-pr-overview"],
            env=env, check=True, timeout=30,
        )

        capture_progressive(workspace, output / "progressive")
        capture_chat(workspace, output / "chat")
        capture_source(workspace, output / "source")
        subprocess.run([
            sys.executable, str(Path(__file__).with_name("shared_calls.py")),
            str(output / "shared-calls"), str(workspace / "code-flow-map.dll"),
        ], check=True, timeout=60)
        subprocess.run([
            sys.executable, str(Path(__file__).with_name("return_lanes.py")),
            str(output / "return-lanes"), "--storybook", str(storybook),
            "--dll", str(workspace / "code-flow-map.dll"),
        ], check=True, timeout=60)


def check_review_colors(storybook, native):
    # A full-window average can hide a completely missing selection or toolbar.
    tokens = json.loads((Path(__file__).resolve().parents[2] / "desktop/storybook/tokens.json").read_text())
    checks = [
        ("long-review-plan", "progressive/native-long-overview", (400, 370, 600, 540), tokens["action"]),
        ("long-review-plan-dark", "progressive/native-long-overview-dark", (400, 370, 600, 540), tokens["action"]),
        ("source-fallback", "progressive/native-source-fallback", (8, 118, 20, 165), tokens["marker"]),
        ("resuming-flows", "progressive/native-resuming-flows", (8, 118, 20, 165), tokens["marker"]),
        ("dark-stack", "progressive/native-dark-stack", (410, 360, 490, 980), tokens["dark"]["stackBlue"]),
        ("dark-stack", "progressive/native-dark-stack", (410, 280, 650, 400), tokens["marker"]),
        ("linked-findings", "progressive/native-linked-finding", (10, 325, 360, 490), "#21252b"),
        ("author-pull-requests", "progressive/native-author-inbox", (420, 10, 1500, 52), tokens["action"]),
        ("review", "native-review", (10, 10, 1160, 52), tokens["action"]),
        ("sidebar", "native-sidebar", (10, 200, 425, 370), tokens["action"]),
        ("dark", "native-dark", (10, 200, 425, 370), tokens["action"]),
        ("sidebar", "native-sidebar", (10, 200, 425, 370), tokens["marker"]),
    ]
    for story, capture, palette in (("dark-stack", "dark-stack", tokens["dark"]),
                                    ("stack-updated", "stack-light", tokens)):
        for state in ("Approved", "Merged", "Review", "Changed"):
            checks.append((story, "progressive/native-" + capture, (410, 290, 1500, 980),
                           palette["inbox" + state]))
    failures = []
    for case, capture_name, region, color in checks:
        rgb = tuple(bytes.fromhex(color[1:]))
        def count(path):
            with Image.open(path) as image:
                return dict((pixel, n) for n, pixel in image.crop(region).convert("RGB").getcolors(100000)).get(rgb, 0)
        expected = count(storybook / f"code-flow-review--window-fixture-{case}.png")
        actual = count(native / f"{capture_name}.png")
        if not expected or actual < expected * 0.60:
            failures.append(f"{case} {region} {color}: Storybook {expected}px, native {actual}px")
    if failures:
        raise SystemExit("Missing review styling: " + ", ".join(failures))


def check_folder_selection(storybook, native):
    # At the fixed 1920 x 1009 viewport only the selected file uses the accent
    # outline below the toolbar. Whole-window drift misses a one-card shift.
    tokens = json.loads((Path(__file__).resolve().parents[2] / "desktop/storybook/tokens.json").read_text())
    accent = ImageColor.getrgb(tokens["accent"])

    def outline(path):
        with Image.open(path) as frame:
            area = frame.convert("RGB").crop((0, 245, 922, 800))
        red, green, blue = ImageChops.difference(area, Image.new("RGB", area.size, accent)).split()
        distance = ImageChops.lighter(red, ImageChops.lighter(green, blue))
        bounds = distance.point(lambda value: 255 if value < 6 else 0).getbbox()
        if not bounds or bounds[2] - bounds[0] < 330:
            raise AssertionError(f"Missing or clipped folder selection in {path}")
        return bounds

    for case in ("folders", "folders-down", "folders-right"):
        expected = outline(storybook / f"code-flow-review--window-fixture-{case}.png")
        actual = outline(native / f"native-{case}.png")
        if any(abs(a - b) > 5 for a, b in zip(expected, actual)):
            raise AssertionError(f"{case} selection moved from {expected} to {actual}")


def compare(storybook, native, output):
    check_review_colors(storybook, native)
    check_folder_selection(storybook, native)
    for state in ("first-frame", "loading", "partial"):
        with Image.open(native / "progressive" / f"native-inbox-{state}.png") as image:
            region = image.convert("RGB").crop((450, 320, 1400, 545))
            if len(region.getcolors(100000) or []) < 12:
                raise SystemExit(f"Empty inbox during {state}")
    inbox_story = storybook / "code-flow-review--window-fixture-author-pull-requests.png"
    inbox_native = native / "progressive" / "native-author-inbox.png"
    with Image.open(inbox_story) as reference, Image.open(inbox_native) as actual:
        if reference.size != actual.size:
            raise SystemExit(f"Author inbox viewport mismatch: {reference.size} vs {actual.size}")
        area = (reference.width // 2 - 560, 75, reference.width // 2 + 560, 740)
        pair = Image.new("RGB", (area[2] - area[0], (area[3] - area[1]) * 2))
        pair.paste(reference.crop(area), (0, 0))
        pair.paste(actual.crop(area), (0, area[3] - area[1]))
        pair.save(output / "author-inbox-comparison.png")
    case_heights = {"review": 178, "sidebar": 178, "dark": 178, "dashboard": 77, "overview": 119, "folders": 178,
                    "folders-down": 178, "folders-right": 178, "folders-filtered": 178, "folders-dark": 178, "diff-search": 178,
                    "diff-search-empty": 178, "diff-scrollbars": 178, "diff-large-font": 178, "code-options": 178,
                    "full-connections": 178, "branch-picker": 178, "generating": 178,
                    "pull-request-overview": 119, "pull-request-overview-dark": 119}
    for case in ("files", "conversations", "notes", "refresh", "shortcuts", "edit", "evidence", "definition", "sidebar-4k",
                 "middle-drag"):
        case_heights[case] = 178
    for case, chrome_height in case_heights.items():
        html_file = storybook / f"code-flow-review--window-fixture-{case}.png"
        native_file = native / f"native-{case}.png"
        html = Image.open(html_file).convert("RGB")
        actual = Image.open(native_file).convert("RGB")
        if html.size != actual.size:
            raise SystemExit(f"{case}: Storybook {html.size}, Windows {actual.size}")
        width, height = html.size
        diff = ImageChops.difference(html, actual)
        header = diff.crop((0, 0, width, chrome_height))
        def drift(image):
            points = image.tobytes()
            return sum(max(rgb) > 24 for rgb in zip(points[::3], points[1::3], points[2::3])) / (
                image.width * image.height
            )

        changed = drift(header)
        full = drift(diff)
        print(f"{case}: {changed:.1%} header drift · {full:.1%} full-window drift")
        sheet = Image.new("RGB", (width, 2 * height + 52), "#eef1f5")
        labels = ImageDraw.Draw(sheet)
        for index, (title, shot) in enumerate([("Storybook", html), ("Windows client", actual)]):
            top = index * (height + 26)
            labels.text((10, top + 7), title, fill="#192534")
            sheet.paste(shot, (0, top + 26))
        sheet.save(output / f"full-window-{case}-comparison.png")
        diff.save(output / f"full-window-{case}-difference.png")
        if changed > 0.18 or full > 0.18:
            raise SystemExit(f"{case}: the complete window has drifted")

    def card_top_left(case):
        image = Image.open(native / f"native-{case}.png").convert("RGB")
        # Find the selected card's blue outline inside the map, excluding its toolbar.
        points = [(x, y) for y in range(218, 350) for x in range(10, 440)
                  if image.getpixel((x, y)) == (41, 78, 179)]
        if not points:
            raise SystemExit(f"{case}: selected card outline not found")
        return min(x for x, _ in points), min(y for _, y in points)

    before = card_top_left("review")
    after = card_top_left("middle-drag")
    if tuple(end - start for start, end in zip(before, after)) != (96, 64):
        raise SystemExit(f"Middle-drag card displacement differs from (96, 64): {before} → {after}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("storybook", type=Path)
    parser.add_argument("output", type=Path)
    sources = parser.add_mutually_exclusive_group(required=True)
    sources.add_argument("--package", type=Path)
    sources.add_argument("--native", type=Path)
    args = parser.parse_args()
    args.output = args.output.resolve()
    args.output.mkdir(parents=True, exist_ok=True)
    if args.package:
        capture(args.package, args.output, args.storybook)
        resize = os.environ.get("CODE_FLOW_CAPTURE_RESIZE_ONLY")
        if resize:
            count = 83 if resize == "presented" else 52
            for frame in range(count):
                with Image.open(args.output / f"native-sidebar-resize-{frame:03}.png") as image:
                    image.verify()
            print(f"Verified {count} sidebar frames")
            sys.exit(0)
    compare(args.storybook, args.native or args.output, args.output)
