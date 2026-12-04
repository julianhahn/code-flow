"""Exercise the native clients' Rust service against the offline review fixture."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile

sys.path.insert(0, str(Path(__file__).resolve().parent / "visual"))
from fixture import prepare


def seed_diagram(workspace):
    state = workspace / "state" / "code-flow" / "review-cache-v1"
    (cached,) = state.glob("*/diff.json")
    comparison = json.loads(cached.read_text(encoding="utf-8"))
    path = "apps/docs-frontend/src/Review.tsx"
    nodes = [
        {"id": "review", "title": "Open the review", "file": path, "layer": "Editor",
         "sequence": 0, "depth": 0, "anchors": [
             {"kind": "call", "line": 1, "show": "Open the publishing controls."},
             {"kind": "return", "line": 2, "show": "Show the publish button."},
         ]},
        {"id": "publish", "title": "Apply the change", "file": "pkgs/docs-worker/src/publish.ts",
         "layer": "Worker", "sequence": 0, "depth": 1, "anchors": [
             {"kind": "return", "line": 1, "show": "Mark the document as published."},
         ]},
    ]
    edges = [{"from": "review", "to": "publish", "kind": "call", "label": "Publish"}]
    bundle = {
        "format": "flowgen-pr-review-v1", "head": comparison["head"], "merge": comparison["merge"],
        "flows": [{
            "title": "Publish the document",
            "graph": {"nodes": nodes, "edges": edges},
            "steps": [{"purpose": "Publish the document", "node": "review",
                       "files": [file["path"] for file in comparison["files"]]}],
        }],
    }
    cached.with_name("view.json").write_text(json.dumps({
        **{key: comparison[key] for key in ["head", "merge", "base"]},
        "kind": "Diagrams", "bundle": json.dumps(bundle),
    }), encoding="utf-8")


def exercise(binary, workspace):
    env = prepare(workspace)
    env["CODE_FLOW_REPO"] = "plancraft/plancraft"
    env["CODE_FLOW_REVIEW_ROOT"] = str(workspace / "plancraft-review")

    def exchange(*requests):
        result = subprocess.run(
            [str(binary), "--desktop-service"],
            input="".join(json.dumps(request) + "\n" for request in requests),
            text=True,
            encoding="utf-8",
            stdout=subprocess.PIPE,
            env=env,
            timeout=90,
            check=True,
        )
        messages = [json.loads(response) for response in result.stdout.splitlines()]
        assert len(messages) == len(requests), messages
        return [message["ok"] for message in messages]

    _, board = exchange(
        {"op": "ping"},
        {"op": "open", "branch": "origin/feature/publishing", "base": "origin/main"},
    )
    assert board["head"]
    file = next(index for index, item in enumerate(board["items"])
                if item["kind"] == "file" and item["path"].endswith("/Review.tsx"))
    _, focused, advanced, again, undone = exchange(
        {"op": "resume"},
        {"op": "select", "index": file},
        {"op": "approve", "value": True},
        {"op": "select", "index": file},
        {"op": "approve", "value": False},
    )
    assert focused["path"].endswith("/Review.tsx"), focused["path"]
    assert "Publish" in focused["diff"]
    assert any(span[0] == "definition" for span in focused["syntax"]), focused["syntax"]
    assert advanced["selected"] == min(file + 1, len(board["items"]) - 1)
    assert again["items"][file]["approved"] is True
    assert undone["items"][file]["approved"] is False
    (resumed,) = exchange({"op": "resume"})
    assert resumed["head"] == board["head"]
    assert resumed["items"][file]["approved"] is False

    seed_diagram(workspace)
    graph, focus, approved, unfocused = exchange(
        {"op": "resume"},
        {"op": "select", "index": 0, "step": 1},
        {"op": "approve", "index": 0, "value": True},
        {"op": "approve", "index": 0, "value": False},
    )
    assert graph["connections"] == [[0, 1]]
    assert graph["items"][0]["steps"][1] == "Show the publish button."
    assert focus["path"].endswith("Review.tsx") and focus["row"] is not None
    assert focus["code_rows"][focus["row"]]["kind"] == "inserted"
    assert approved["items"][0]["approved"] is True and approved["selected"] == 1
    assert unfocused["items"][0]["approved"] is False and unfocused["selected"] == 0

    (review,) = exchange({"op": "resume", "flow_diff": True})
    flow = review["flow_diff"]
    assert sum(row["kind"] == "heading" for row in flow["rows"]) > 1
    assert flow["rows"][flow["row"]]["file"].endswith("Review.tsx")
    _, cached = exchange(
        {"op": "resume", "flow_diff": True},
        {"op": "select", "index": 1, "flow_diff": True, "known_flow": flow["key"]},
    )
    assert cached["flow_diff"]["key"] == flow["key"]
    assert "rows" not in cached["flow_diff"] and cached["flow_diff"]["row"] > flow["row"]
    _, _, dark = exchange({"op": "resume"}, {"op": "theme", "light": False}, {"op": "resume"})
    assert dark["light_mode"] is False
    file_index = next(i for i, item in enumerate(dark["items"])
                      if item["kind"] == "file" and item["path"].endswith("Review.tsx"))
    restored, marked = exchange(
        {"op": "resume"},
        {"op": "approve", "index": file_index, "value": True, "stay": True},
    )
    assert marked["selected"] == restored["selected"]
    assert marked["items"][file_index]["approved"] is True


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="code-flow-service-") as directory:
        exercise(Path(sys.argv[1]).resolve(), Path(directory))
