"""Exercise the native clients' Rust service against the offline review fixture."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import uuid

sys.path.insert(0, str(Path(__file__).resolve().parent / "visual"))
from fixture import prepare


def seed_diagram(workspace, split=False):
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
    if split:
        files = bundle["flows"][0]["steps"][0]["files"]
        model = "libs/dbtypes/src/document.ts"
        files.remove(model)
        bundle["flows"].append({
            "title": "Change the document model",
            "graph": {"nodes": [{**nodes[0], "id": "model", "file": model}], "edges": []},
            "steps": [{"purpose": "Update types", "node": "model", "files": [model]}],
        })
    cached.with_name("view.json").write_text(json.dumps({
        **{key: comparison[key] for key in ["head", "merge", "base"]},
        "kind": "Diagrams", "bundle": json.dumps(bundle),
    }), encoding="utf-8")
    return bundle


def exercise(binary, workspace):
    env = prepare(workspace)
    env["CODE_FLOW_REPO"] = "plancraft/plancraft"
    env["CODE_FLOW_REVIEW_ROOT"] = str(workspace / "plancraft-review")

    def exchange(*requests, expect_error=False):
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
        if expect_error:
            return messages[-1]["error"]
        return [message["ok"] for message in messages]

    env["CODE_FLOW_REVIEW_ROOT"] = str(workspace / "missing-review")
    error = exchange({"op": "open", "pr": 42}, expect_error=True)
    assert "missing-review" in error and "CODE_FLOW_REVIEW_ROOT" in error, error
    env["CODE_FLOW_REVIEW_ROOT"] = str(workspace / "plancraft-review")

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
    ordered_files = [entry["index"] for entry in board["folder_map"]["files"]]
    # Frontend has one file. Approval must not jump to Shared.
    assert advanced["selected"] == file
    _, _, marked, _, skipped, _, _, _ = exchange(
        {"op": "resume"},
        {"op": "select", "index": ordered_files[1]},
        {"op": "approve", "value": True},
        {"op": "select", "index": ordered_files[0]},
        {"op": "approve", "value": True},
        {"op": "approve", "index": ordered_files[0], "value": False},
        {"op": "approve", "index": ordered_files[1], "value": False},
        {"op": "select", "index": file},
    )
    assert marked["selected"] == skipped["selected"] == ordered_files[2]
    assert again["items"][file]["approved"] is True
    assert undone["items"][file]["approved"] is False
    (resumed,) = exchange({"op": "resume"})
    assert resumed["head"] == board["head"]
    assert resumed["items"][file]["approved"] is False
    recent, matching, absent = exchange(
        {"op": "recent"},
        {"op": "branch-options", "query": "FEAT PUB"},
        {"op": "branch-options", "query": "does-not-exist"},
    )
    assert recent["recent"] == [{
        "mode": "branch", "value": "origin/feature/publishing",
        "title": "origin/feature/publishing", "base": "origin/main",
    }, {"mode": "pr", "title": "Review document publishing", "value": "42"}]
    assert "origin/feature/publishing" in matching["options"]
    assert absent["options"] == []

    flow_bundle = seed_diagram(workspace)
    graph, focus, approved, unfocused = exchange(
        {"op": "resume"},
        {"op": "select", "index": 0, "step": 1},
        {"op": "approve", "index": 0, "value": True},
        {"op": "approve", "index": 0, "value": False},
    )
    assert graph["connections"] == [[0, 1]]
    assert graph["routes"] == [{"from": 0, "to": 1, "kind": "call", "label": "Publish", "anchor": None}]
    assert graph["items"][0]["steps"][1] == "Show the publish button."
    assert focus["path"].endswith("Review.tsx") and focus["row"] is not None
    assert focus["editor_target"] == {"path": "apps/docs-frontend/src/Review.tsx", "line": 2}
    assert focus["reference_summary"].startswith("Reference links for apps/docs-frontend/src/Review.tsx")
    assert focus["code_rows"][focus["row"]]["kind"] == "inserted"
    assert approved["items"][0]["approved"] is True and approved["selected"] == 1
    _, _, _, undone_step = exchange(
        {"op": "resume"},
        {"op": "approve", "index": 0, "value": True},
        {"op": "select", "index": 0, "step": 1},
        {"op": "approve", "value": False},
    )
    assert (undone_step["selected"], undone_step["step"]) == (0, 1), "Undo reset the source step"
    assert unfocused["items"][0]["approved"] is False and unfocused["selected"] == 0
    _, first, second_step, next_box, previous_step = exchange(
        {"op": "resume"},
        {"op": "select", "index": 0, "step": 0},
        {"op": "navigate", "unit": "step", "direction": 1},
        {"op": "navigate", "unit": "step", "direction": 1},
        {"op": "navigate", "unit": "step", "direction": -1},
    )
    assert (first["selected"], first["step"]) == (0, 0)
    assert (second_step["selected"], second_step["step"]) == (0, 1)
    assert (next_box["selected"], next_box["step"]) == (1, 0)
    assert (previous_step["selected"], previous_step["step"]) == (0, 1)
    _, folder, filtered, selected_spec = exchange(
        {"op": "resume"},
        {"op": "folders"},
        {"op": "folders", "hide_specs": True},
        {"op": "select", "index": next(i for i, item in enumerate(graph["items"]) if item["path"].endswith("model.spec.ts"))},
    )
    assert folder["active_flow"] is None and folder["path"].endswith("document.ts")
    assert [entry["column"] for entry in folder["folder_map"]["files"]] == [
        "DBTypes", "DBTypes", "DBTypes", "Frontend", "Shared", "Backend", "Other",
    ]
    assert filtered["folder_map"]["visible"] == 6 and filtered["folder_map"]["hide_specs"]
    assert selected_spec["path"].endswith("model.spec.ts") and not selected_spec["folder_map"]["hide_specs"]
    _, _, cached_folder = exchange(
        {"op": "resume"}, {"op": "folders"},
        {"op": "navigate", "unit": "box", "direction": 1, "known_folder": folder["folder_map"]["key"]},
    )
    assert "files" not in cached_folder["folder_map"]
    assert cached_folder["path"].endswith("Review.tsx")
    _, _, down, right, boundary, left, up, hidden, skip, last = exchange(
        {"op": "resume"}, {"op": "folders"},
        {"op": "navigate", "unit": "step", "direction": 1},
        {"op": "navigate", "unit": "box", "direction": 1},
        {"op": "navigate", "unit": "step", "direction": 1},
        {"op": "navigate", "unit": "box", "direction": -1},
        {"op": "navigate", "unit": "step", "direction": -1},
        {"op": "folders", "hide_specs": True},
        {"op": "navigate", "unit": "step", "direction": 1},
        {"op": "navigate", "unit": "step", "direction": 1},
    )
    assert down["path"].endswith("model.spec.ts")
    assert right["path"].endswith("Review.tsx") and boundary["path"] == right["path"]
    assert left["path"].endswith("document.ts") and up["path"] == hidden["path"] == left["path"]
    assert skip["path"].endswith("model.ts") and last["path"] == skip["path"]
    _, first_hit, next_hit, previous_hit, absent = exchange(
        {"op": "resume"},
        {"op": "search", "query": "PUBLISHED"},
        {"op": "search", "query": "PUBLISHED", "direction": 1,
         "visible_file": folder["selected"]},
        {"op": "search", "query": "PUBLISHED", "direction": -1},
        {"op": "search", "query": "does-not-exist"},
    )
    assert first_hit["review"]["path"].endswith("document.ts")
    assert first_hit["total"] == 2 and next_hit["position"] == 2
    assert next_hit["review"] is None and next_hit["hit"]["row"] > first_hit["hit"]["row"]
    assert previous_hit["hit"] == first_hit["hit"] and absent["total"] == 0
    _, start, wrapped = exchange(
        {"op": "resume"},
        {"op": "search", "query": "publish"},
        {"op": "search", "query": "publish", "direction": -1},
    )
    assert start["path"] != wrapped["path"] and wrapped["position"] == wrapped["total"]
    assert "changed file" in exchange(
        {"op": "resume"},
        {"op": "definition", "path": "../source.ts", "line": 1, "column": 1},
        expect_error=True,
    )

    (review,) = exchange({"op": "resume", "flow_diff": True})
    flow = review["flow_diff"]
    # Section headings already separate files. Synthetic blank rows would
    # shift the selected source and all later changed lines.
    for previous, row in zip(flow["rows"], flow["rows"][1:]):
        if row.get("kind") == "heading":
            assert previous["text"] or previous.get("number")
    assert sum(row["kind"] == "heading" for row in flow["rows"]) > 1
    assert flow["rows"][flow["row"]]["file"].endswith("Review.tsx")
    _, cached = exchange(
        {"op": "resume", "flow_diff": True},
        {"op": "select", "index": 1, "flow_diff": True, "known_flow": flow["key"]},
    )
    assert cached["flow_diff"]["key"] == flow["key"]
    assert "rows" not in cached["flow_diff"] and cached["flow_diff"]["row"] > flow["row"]
    evidence = next(entry for entry in review["evidence"] if entry["path"] == "README.md")
    assert evidence["changed"] == 1
    assert any("Old publishing guide" in row for row in evidence["rows"])
    _, picked, accepted, reverted = exchange(
        {"op": "resume"},
        {"op": "select", "index": evidence["index"], "evidence": True, "flow_diff": True},
        {"op": "evidence-approve", "indices": [evidence["index"]], "value": True},
        {"op": "evidence-approve", "indices": [evidence["index"]]},
    )
    assert picked["evidence_focus"] and picked["flow_diff"]["row"] is not None
    selected_change = picked["flow_diff"]["rows"][picked["flow_diff"]["row"]]
    assert selected_change["kind"] == "deleted" and "Old publishing guide" in selected_change["text"], selected_change
    assert picked["editor_target"] is None
    assert accepted["items"][evidence["index"]]["approved"]
    assert accepted["evidence_focus"] and accepted["path"] == review["evidence"][2]["path"]
    assert not reverted["items"][evidence["index"]]["approved"]
    assert accepted["approved"] == reverted["approved"]
    _, _, dark = exchange({"op": "resume"}, {"op": "theme", "light": False}, {"op": "resume"})
    assert dark["light_mode"] is False
    assert dark["code_font_size"] == 13
    saved, = exchange({"op": "code-font-size", "size": 18})
    assert saved["size"] == 18
    assert "from 8 to 24" in exchange({"op": "code-font-size", "size": 25}, expect_error=True)
    dark, = exchange({"op": "resume"})
    assert dark["code_font_size"] == 18
    file_index = next(i for i, item in enumerate(dark["items"])
                      if item["kind"] == "file" and item["path"].endswith("Review.tsx"))
    restored, marked = exchange(
        {"op": "resume"},
        {"op": "approve", "index": file_index, "value": True, "stay": True},
    )
    assert marked["selected"] == restored["selected"]
    assert marked["items"][file_index]["approved"] is True
    assert "not tracked" in exchange({"op": "resume"},
        {"op": "open-in-zed", "path": "README.md"}, expect_error=True)
    path = workspace / "portable flow.json"
    invalid = {**flow_bundle, "head": "0" * 40}
    path.write_text(json.dumps(invalid), encoding="utf-8")
    assert "different PR comparison" in exchange({"op": "resume"},
        {"op": "import-flow", "path": str(path)}, expect_error=True)
    flow_bundle["flows"][0]["graph"]["nodes"][0]["title"] = "Read the imported review"
    flow_bundle["flows"][0]["graph"]["edges"][0]["fromAnchor"] = 0
    path.write_text(json.dumps(flow_bundle), encoding="utf-8")
    _, imported = exchange({"op": "resume"}, {"op": "import-flow", "path": str(path), "flow_diff": True,
                             "known_flow": flow["key"]})
    assert imported["items"][0]["title"] == "Read the imported review"
    assert imported["items"][0]["node"] == 0
    assert imported["items"][0]["locations"][0] == {
        "line": 1, "kind": "call", "changed": True, "side": "head"
    }
    assert imported["routes"][0]["anchor"] == 0
    assert imported["view_id"] != graph["view_id"] and "rows" in imported["flow_diff"]
    reopened, = exchange({"op": "resume"})
    assert reopened["view_id"] == imported["view_id"]

    token = uuid.uuid4().hex
    marker = Path(tempfile.gettempdir()) / f"code-flow-cancel-{token}"
    try:
        marker.touch(exist_ok=False)
        assert "Diagram generation stopped" in exchange({"op": "resume"},
            {"op": "generate-diagrams", "cancel_token": token}, expect_error=True)
        assert not marker.exists()
    finally:
        marker.unlink(missing_ok=True)
    still_open, = exchange({"op": "resume"})
    assert still_open["view_id"] == imported["view_id"]

    # A flow with no boxes still has a keyboard route through its files.
    diagram_files = flow_bundle["flows"][0]["steps"][0]["files"]
    other = [file for file in diagram_files if file.endswith(("/format.ts", "/model.spec.ts"))]
    assert len(other) == 2
    flow_bundle["flows"][0]["steps"][0]["files"] = [file for file in diagram_files if file not in other]
    flow_bundle["flows"].append({
        "title": "Other changed files",
        "steps": [{"purpose": "Review remaining changes", "files": other}],
    })
    path.write_text(json.dumps(flow_bundle), encoding="utf-8")
    _, _, first, second, back, previous = exchange(
        {"op": "resume"},
        {"op": "import-flow", "path": str(path)},
        {"op": "navigate", "unit": "flow", "direction": 1},
        {"op": "navigate", "unit": "step", "direction": 1},
        {"op": "navigate", "unit": "box", "direction": -1},
        {"op": "navigate", "unit": "flow", "direction": -1},
    )
    assert first["active_flow_title"] == "Other changed files" and first["evidence_focus"]
    assert first["path"] == first["evidence"][0]["path"]
    assert second["path"] == first["evidence"][1]["path"]
    assert back["path"] == first["path"]
    assert previous["active_flow_title"] == "Publish the document"
    _, _, last, retained, undo_last = exchange(
        {"op": "resume"}, {"op": "navigate", "unit": "flow", "direction": 1},
        {"op": "navigate", "unit": "box", "direction": 1},
        {"op": "evidence-approve", "indices": [second["selected"]], "value": True},
        {"op": "evidence-approve", "indices": [second["selected"]], "value": False},
    )
    assert all(r["selected"] == second["selected"] and r["evidence_focus"] for r in (last, retained, undo_last))


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="code-flow-service-") as directory:
        exercise(Path(sys.argv[1]).resolve(), Path(directory))
