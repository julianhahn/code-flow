"""Capture full native windows in an isolated offline review and compare Storybook."""
import argparse
import hashlib
import json
import os
import subprocess
import sys
import tempfile
from pathlib import Path
from zipfile import ZipFile

from PIL import Image, ImageChops, ImageDraw

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from desktop_service import prepare, seed_diagram


def capture(package, output):
    with tempfile.TemporaryDirectory(prefix="code-flow-full-window-") as name:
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
        for flags in ([], ["--capture-sidebar-wide"]):
            subprocess.run(
                [str(workspace / "code-flow-winforms.exe"), "--capture-review", str(output), *flags],
                env=env, check=True, timeout=30,
            )
        # Windows needs an executable shim. Exercise the real gh entry point with
        # the same pinned fixture metadata used by the GTK screenshot suite.
        source = workspace / "FixtureGitHub.cs"
        source.write_text(
            "using System; using System.IO; static class FixtureGitHub { "
            "static int Main(string[] args) { "
            'if (args.Length > 1 && args[0] == "api") { '
            'if (Array.IndexOf(args, "search/issues") >= 0 && '
            'Array.Exists(args, arg => arg.StartsWith("q=repo:plancraft/plancraft is:pr in:title"))) { '
            'Console.Write(File.ReadAllText(Environment.GetEnvironmentVariable("CODE_FLOW_PR_SEARCH_FIXTURE"))); return 0; } '
            'if (args[1] == "repos/plancraft/plancraft/pulls/42") { '
            'Console.Write(File.ReadAllText(Environment.GetEnvironmentVariable("CODE_FLOW_PR_REST_FIXTURE"))); return 0; } '
            'return 1; } '
            'if (args.Length < 3 || args[0] != "pr" || args[1] != "view" || args[2] != "42") return 1; '
            'if (Environment.GetEnvironmentVariable("CODE_FLOW_USE_REST_FIXTURE") == "1") { '
            'Console.Error.Write("GraphQL: query rejected"); return 1; } '
            'Console.Write(File.ReadAllText(Environment.GetEnvironmentVariable("CODE_FLOW_PR_FIXTURE"))); '
            "return 0; } }",
            encoding="utf-8",
        )
        compiler = Path(os.environ["SystemRoot"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        subprocess.run([str(compiler), "/nologo", f"/out:{workspace / 'gh.exe'}", str(source)],
                       env=env, check=True, timeout=30)
        env["CODE_FLOW_PR_FIXTURE"] = str(workspace / "pr.json")
        fixture = json.loads((workspace / "pr.json").read_text(encoding="utf-8"))
        rest = workspace / "pr-rest.json"
        rest.write_text(json.dumps({
            "number": 42, "title": fixture["title"], "state": "open", "body": fixture["body"],
            "html_url": fixture["url"], "draft": False, "changed_files": 7, "additions": 12, "deletions": 4,
            "head": {"ref": fixture["headRefName"], "sha": fixture["headRefOid"]},
            "base": {"ref": fixture["baseRefName"], "sha": fixture["baseRefOid"]},
        }), encoding="utf-8")
        env["CODE_FLOW_PR_REST_FIXTURE"] = str(rest)
        search = workspace / "pr-search.json"
        search.write_text(json.dumps([{"number": 42, "title": fixture["title"], "state": "open"}]), encoding="utf-8")
        env["CODE_FLOW_PR_SEARCH_FIXTURE"] = str(search)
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

        by_number, by_title = call({"op": "pr-options", "query": "#42"},
                                   {"op": "pr-options", "query": "document publishing"})
        assert by_number["options"][0]["number"] == by_title["options"][0]["number"] == 42
        assert by_number["options"][0]["title"] == by_title["options"][0]["title"] == fixture["title"]
        env["CODE_FLOW_USE_REST_FIXTURE"] = "1"
        fallback, = call({"op": "open", "pr": 42})
        assert fallback["overview"]["title"] == fixture["title"] and fallback["head"] == fixture["headRefOid"]
        env.pop("CODE_FLOW_USE_REST_FIXTURE")
        pr, = call({"op": "open", "pr": 42})
        assert pr["overview"]["state"] == "Open" and pr["overview"]["decision"] == "Approved"
        assert pr["overview"]["checks"] == "Checks: no failures" and pr["overview"]["files"] == 7
        assert pr["overview"]["additions"] == 12 and pr["overview"]["deletions"] == 4
        pr_cache, = [entry for entry in (state / "review-cache-v1").glob("*/diff.json") if entry != cached]
        pr_cache.with_name("view.json").write_bytes(cached.with_name("view.json").read_bytes())
        last_review = state / "last-review.json"
        legacy_selection = json.loads(last_review.read_text(encoding="utf-8"))
        legacy_selection.pop("metadata")
        last_review.write_text(json.dumps(legacy_selection), encoding="utf-8")
        before, overview, after = call({"op": "resume-cached"}, {"op": "pr-overview"}, {"op": "resume-cached"})
        assert before["overview"] is None
        assert overview == pr["overview"] and overview["purpose"]
        assert after["overview"] == overview and after["head"] == before["head"]
        history_path = state / "recent-selections.json"
        existing = json.loads(history_path.read_text(encoding="utf-8"))
        history = [existing[0], *[
            {"mode": "pr", "value": str(number), "title": title}
            for number, title in ((41, "Update the document preview"), (40, "Add publishing checks"),
                                  (39, "Improve export settings"))
        ], *existing[1:]]
        history_path.write_text(json.dumps(history), encoding="utf-8")
        for entry in history[1:4]:
            number = int(entry["value"])
            scope = f"plancraft/plancraft:pr:{number}"
            directory = pr_cache.parent.parent / hashlib.sha256(scope.encode()).hexdigest()
            directory.mkdir()
            diff = json.loads(pr_cache.read_text(encoding="utf-8"))
            (directory / "diff.json").write_text(json.dumps({**diff, "scope": scope}), encoding="utf-8")
            (directory / "pr.json").write_text(
                json.dumps({**fixture, "number": number, "title": entry["title"]}), encoding="utf-8")
        first, resumed, reordered = call({"op": "recent"}, {"op": "resume-cached", "pr": 41}, {"op": "recent"})
        assert first["cached_prs"] == [42, 41, 40]
        assert [entry["value"] for entry in first["recent"] if entry["mode"] == "pr"] == ["42", "41", "40", "39"]
        assert resumed["pr"] == 41 and resumed["overview"]["title"] == "Update the document preview"
        assert reordered["cached_prs"] == [41, 42, 40] and reordered["last"]["pr"] == 41
        _, draft = call({"op": "resume-cached", "pr": 42}, {"op": "pr-review-prompt"})
        assert draft["prompt"].startswith("Review PR #42")
        assert "full diff" in draft["prompt"] and "Report in chat." in draft["prompt"]
        subprocess.run(
            [str(workspace / "code-flow-winforms.exe"), "--capture-review", str(output), "--capture-pr-overview"],
            env=env, check=True, timeout=30,
        )


def compare(storybook, native, output):
    case_heights = {"review": 178, "sidebar": 178, "dark": 178, "dashboard": 77, "startup-loading": 77, "overview": 119, "folders": 178,
                    "folders-filtered": 178, "folders-dark": 178, "diff-search": 178,
                    "diff-search-empty": 178, "diff-scrollbars": 178, "diff-large-font": 178, "code-options": 178,
                    "map-options": 178, "full-connections": 178, "branch-picker": 178, "generating": 178,
                    "pull-request-overview": 119, "pull-request-overview-dark": 119, "pr-finder": 119, "pr-history": 77, "pr-review-draft": 178}
    for case in ("files", "conversations", "notes", "refresh", "shortcuts", "edit", "evidence", "definition", "sidebar-4k",
                 "middle-drag", "divider", "divider-right", "divider-4k"):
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
                  if image.getpixel((x, y)) == (7, 90, 182)]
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
        capture(args.package, args.output)
    compare(args.storybook, args.native or args.output, args.output)
