"""Exercise a step in the gap between two real Git hunks."""
import json
from pathlib import Path
import shutil
import subprocess
import sys

from window_capture import window_workspace
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from desktop_service import prepare, seed_diagram
from windows_progressive import install_fixture_commands


def capture(payload, output):
    output.mkdir(parents=True, exist_ok=False)
    with window_workspace("code-flow-source-", output) as name:
        root = Path(name)
        env = prepare(root, trace=True, definition=True)
        env.update(CODE_FLOW_REPO="plancraft/plancraft", CODE_FLOW_SOURCE_FIXTURE="1",
                   CODE_FLOW_REVIEW_ROOT=str(root / "plancraft-review"))
        for file in ("code-flow.exe", "code-flow-winforms.exe", "code-flow-map.dll"):
            shutil.copyfile(payload / file, root / file)

        def exchange(*requests):
            result = subprocess.check_output([str(root / "code-flow.exe"), "--desktop-service"],
                env=env, input="".join(json.dumps(r) + "\n" for r in requests),
                text=True, encoding="utf-8", timeout=30)
            return [json.loads(line)["ok"] for line in result.splitlines()]

        exchange({"op":"open", "branch":"origin/feature/publishing", "base":"origin/main"})
        bundle = seed_diagram(root)
        anchors = bundle["flows"][0]["graph"]["nodes"][0]["anchors"]
        anchors[0].update(line=6, show="Check the ready state.")
        anchors[1].update(line=2, show="Prepare the document.")
        view, = (root / "state/code-flow/review-cache-v1").glob("*/view.json")
        data = json.loads(view.read_text(encoding="utf-8"))
        data["bundle"] = json.dumps(bundle)
        view.write_text(json.dumps(data), encoding="utf-8")
        subprocess.run([str(root / "code-flow-winforms.exe"), "--capture-review", str(output)],
                       env=env, check=True, timeout=30)
        initial, changed, restored = exchange({"op":"resume", "flow_diff":True},
            {"op":"select", "index":0, "step":1, "flow_diff":True},
            {"op":"select", "index":0, "step":0, "flow_diff":True})
        for board in (initial, restored):
            diff = board["flow_diff"]
            selected = diff["rows"][diff["row"]]
            assert selected.get("number") == 6 and selected["text"].strip() == '"ready",', selected
            assert any(span[1] == diff["row"] for span in diff["syntax"])
            assert selected["kind"] == "context" and board["row"] is None
            assert diff["rows"][diff["row"] - 1]["number"] == 5
            assert diff["rows"][diff["row"] + 1]["number"] == 7
        patch = changed["flow_diff"]
        assert patch["rows"][patch["row"]]["kind"] == "inserted"
        assert (output / "native-source-frame-008.png").exists()
        install_fixture_commands(root, env)
        shutil.copyfile(root / "gh.exe", root / "zed.exe")
        env.pop("CODE_FLOW_SOURCE_FIXTURE")
        env["CODE_FLOW_DEFINITION_FIXTURE"] = "1"
        subprocess.run([str(root / "code-flow-winforms.exe"), "--capture-review", str(output)],
                       env=env, check=True, timeout=30)
        for mode in ("gpu", "text"):
            assert (output / f"native-definition-{mode}.png").exists()
        review = root / "plancraft-review"
        file = "libs/dbtypes/src/model.ts"
        assert (root / "zed-args").read_text().splitlines() == ["--new", str(review), str(review / file) + ":39:17"]
        file = "apps/docs-frontend/src/Review.tsx"
        exchange({"op":"resume"}, {"op":"open-in-zed", "path":file, "line":2})
        assert (root / "zed-args").read_text().splitlines() == ["--new", str(review), str(review / file) + ":2:1"]
        anchors[0]["side"] = "base"
        data["bundle"] = json.dumps(bundle)
        view.write_text(json.dumps(data), encoding="utf-8")
        _, base = exchange({"op":"resume"}, {"op":"select", "index":0, "step":0, "flow_diff":True})
        diff = base["flow_diff"]
        assert diff["rows"][diff["row"]]["side"] == "base"
        assert any("loadDraft" in row["text"] for row in diff["rows"] if row.get("side") == "base")
        assert any("prepareModel" in row["text"] for row in initial["flow_diff"]["rows"] if row.get("side") == "head")


if __name__ == "__main__":
    capture(Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve())
