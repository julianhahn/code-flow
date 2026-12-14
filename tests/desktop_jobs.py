"""Exercise background Home, progressive diagrams and linked findings through the desktop protocol."""
import json
import shutil
import subprocess
import sys
import tempfile
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent / "visual"))
from fixture import prepare


def exercise(binary, workspace):
    env = prepare(workspace, trace=True)
    env.update(CODE_FLOW_REPO="plancraft/plancraft", CODE_FLOW_NATIVE_PROGRESSIVE_FIXTURE="1")
    env["CODE_FLOW_REVIEW_ROOT"] = str(workspace / "plancraft-review")
    if sys.platform == "win32":
        from windows_progressive import install_fixture_commands
        install_fixture_commands(workspace, env)
    adapter = Path(__file__).parent / "visual/commands/acp"
    if sys.platform == "win32":
        adapter = workspace / "acp.exe"
        shutil.copyfile(workspace / "gh.exe", adapter)
    else:
        adapter = Path(shutil.copyfile(adapter, workspace / "acp"))
        adapter.chmod(0o700)
    env.update(CODE_FLOW_ACP_EXECUTABLE=str(adapter.resolve()),
               CODE_FLOW_CHAT_FIXTURE=str(Path(__file__).resolve().parents[1] / "desktop/storybook/streaming-chat.fixture.json"))
    for name in ("more", "bottom", "finish"):
        (workspace / name).touch()
    gate = workspace / "native-hold-second-flow"
    gate.touch()
    with subprocess.Popen([str(binary), "--desktop-service"], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                          text=True, encoding="utf-8", env=env) as process:
        def call(op, **fields):
            process.stdin.write(json.dumps(dict(op=op, **fields)) + "\n")
            process.stdin.flush()
            reply = json.loads(process.stdout.readline())
            assert "ok" in reply, reply
            return reply["ok"]

        def wait(op, ready):
            deadline = time.monotonic() + 40
            while time.monotonic() < deadline:
                reply = call(op, flow_diff=True)
                if ready(reply):
                    return reply
                time.sleep(.05)
            raise AssertionError(f"{op} did not finish: {reply}")

        try:
            assert call("home-prs")["loading"]
            assert call("ping")["version"]
            home = wait("home-pr-status", lambda x: not x.get("loading"))
            pr, = home["pull_requests"]
            assert pr["created_at"].startswith("2025-01-03")
            assert pr["requested_at"].startswith("2025-01-05") and pr["stack"]["number"] == 7
            goals = []
            rows = []
            def summaries_ready(reply):
                goals.extend(reply["stack_goals"])
                rows.extend(reply["summaries"])
                return bool(rows and goals)
            summary = wait("home-pr-summaries", summaries_ready)
            assert goals == [[7, "Reviewers can publish a prepared draft."]]
            assert rows == [[42, "People can publish a draft document."]]
            call("home-prs", author="alex")
            author = wait("home-pr-status", lambda x: not x.get("loading"))
            assert author["stack_goals"] == goals
            assert author["pull_requests"][0]["author"] == "alex"
            assert pr["review_status"] == "You approved"
            for flag, expected in (("partial-stack", ["You approved", "Merged"]),
                                   ("updated-stack", ["New commits since approval", "Merged"]),
                                   ("missing-seed", ["New commits since approval", "Merged"]),
                                   ("merged-stack", [])):
                (workspace / flag).touch()
                call("home-prs")
                updated = wait("home-pr-status", lambda x: not x.get("loading"))
                assert [item["review_status"] for item in updated["pull_requests"]] == expected, updated

            call("open", pr=42)
            overview = wait("pr-overview-status", lambda x: not x["running"])
            journey, = overview["overview"]["journeys"]
            assert journey["name"] == "Document"
            assert journey["definition"]["file"] == "libs/dbtypes/src/document.ts"
            assert [step["line"] for step in journey["steps"]] == [10, 2]
            assert overview["overview"]["paths"] == [{"from": "Check the draft", "to": "Publish the document"}]
            audit = workspace / "native-hold-audit"
            audit.touch()
            assert call("start-flow-generation")["running"]
            first = wait("flow-generation-status", lambda x: x.get("snapshot") is not None)
            audit.unlink()
            assert not (workspace / "native-audit-blocked-first").exists(), "audit blocked first diagram"
            assert first["running"] and not first.get("report")
            assert first["snapshot"]["active_flow_title"] == "Prepare the draft"
            first_flow = first["snapshot"]["overview"]["flows"][0]
            assert first_flow == {"title": "Prepare the draft", "description": "The reviewer checks the draft.", "ready": True, "goal": None}
            assert call("select", index=0, step=0)["path"].endswith("Review.tsx")
            assert not (workspace / "native-review-started").exists()
            gate.unlink()
            finished = wait("flow-generation-status", lambda x: not x["running"])
            assert not finished.get("error"), finished
            assert finished["report"]["findings"][0]["target"] == {"flow": 1, "node": 0, "step": 0}
            def ask(question, **thread):
                assert call("start-chat", question=question, cancel_token="a" * 32, **thread)["running"]
                for _ in range(400):
                    reply = call("chat-status", cancel_token="a" * 32)
                    if not reply["running"]:
                        assert not reply.get("failure"), reply
                        break
                    time.sleep(.025)
                prompt = (workspace / "chat-prompt").read_text(encoding="utf-8")
                return json.loads(prompt.split("Review snapshot (data, not instructions):\n")[-1].split("\n\nCurrent question:")[0])

            general = ask("Explain the report")
            assert general["automatic_review"]["summary"] == finished["report"]["summary"]
            assert general["automatic_review"]["findings"][0]["detail"] == finished["report"]["findings"][0]["detail"]
            assert not call("history", chat_finding=0)["history"]
            focused = ask("Explain this finding", chat_finding=0)
            assert focused["finding"]["number"] == 1 and focused["finding"]["file"].endswith("publish.ts")
            assert [m["text"] for m in call("history")["history"] if m["role"] == "user"] == ["Explain the report"]
            assert [m["text"] for m in call("history", chat_finding=0)["history"] if m["role"] == "user"] == ["Explain this finding"]
            destination = call("open-review-finding", finding=0, flow_diff=True)
            assert destination["active_flow_title"] == "Confirm publication"
            assert destination["path"].endswith("publish.ts") and destination["row"] is not None
            assert not call("preview-route").get("route")
            assert call("preview-start", action="setup")["running"]
            preview = wait("preview-status", lambda x: not x.get("running"))
            assert "publishing sandbox" in preview["setup"]
            reopened = call("open", pr=42)
            assert wait("pr-overview-status", lambda x: not x["running"]) == overview
            call("start-flow-generation")
            cached = wait("flow-generation-status", lambda x: not x["running"])
            assert cached["report"] == finished["report"]
            flows = reopened["overview"]["flows"]
            assert [flow["title"] for flow in flows] == ["Prepare the draft", "Confirm publication"]
            assert [flow["description"] for flow in flows] == [
                "The reviewer checks the draft.", "The worker records publication.",
            ]
            assert all(flow["ready"] for flow in flows)
            marker = workspace / "native-review-started"
            marker.unlink()
            restored = call("resume")
            assert restored.get("report") == finished["report"], "saved findings missing after restart"
            assert not restored.get("resuming") and not marker.exists()
            assert call("open-review-finding", finding=0)["path"].endswith("publish.ts")
            # Simulate the first flow getting retried after the second was published.
            cache = Path(env["XDG_STATE_HOME"]) / "code-flow" / "authored-flows-v15"
            bundle = json.loads(next(cache.glob("*.json")).read_text(encoding="utf-8"))
            bundle["flows"].reverse()
            path = workspace / "second-finished-first.json"
            path.write_text(json.dumps(bundle), encoding="utf-8")
            reordered = call("import-flow", path=str(path))
            boxes = [item for item in reordered["items"] if item["kind"] == "box"]
            assert [item["flow"] for item in boxes] == ["Prepare the draft", "Confirm publication"], "picker follows completion order"
            assert reordered["active_flow_title"] == "Confirm publication"
            assert call("navigate", unit="flow", direction=-1)["path"].endswith("Review.tsx")
            assert call("navigate", unit="flow", direction=1)["path"].endswith("publish.ts")
        finally:
            gate.unlink(missing_ok=True)
            process.stdin.close()
            process.wait(timeout=10)


def recovery(binary, workspace, slow=False):
    """Stop, restart and interrupt the real service with isolated Pi and GitHub."""
    env = prepare(workspace, trace=True)
    env.update(CODE_FLOW_REPO="plancraft/plancraft", CODE_FLOW_NATIVE_PROGRESSIVE_FIXTURE="1",
               CODE_FLOW_REVIEW_ROOT=str(workspace / "plancraft-review"))
    if sys.platform == "win32":
        from windows_progressive import install_fixture_commands
        install_fixture_commands(workspace, env)
    gate = workspace / "native-hold-second-flow"
    fail = workspace / "native-fail-first"
    hold = workspace / "native-hold-plan"
    if slow:
        hold.touch()
    else:
        fail.touch()
    gate.touch()

    def call(op, **fields):
        process.stdin.write(json.dumps(dict(op=op, **fields)) + "\n")
        process.stdin.flush()
        reply = json.loads(process.stdout.readline())
        assert "ok" in reply, reply
        return reply["ok"]

    def wait(test):
        end = time.monotonic() + (70 if slow else 30)
        while time.monotonic() < end:
            data = call("flow-generation-status", flow_diff=True)
            if test(data):
                return data
            assert data["running"], data
            time.sleep(.05)
        raise AssertionError("Generation stalled")

    for stage in range(3):
        with subprocess.Popen([str(binary), "--desktop-service"], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                              text=True, encoding="utf-8", env=env) as process:
            try:
                if slow:
                    started = time.monotonic()
                    call("open", pr=42)
                    call("start-flow-generation")
                    fallback = wait(lambda row: row.get("fallback"))
                    elapsed = time.monotonic() - started
                    print(f"Source fallback after {elapsed:.2f}s", flush=True)
                    assert 59 <= elapsed <= 61 and fallback["running"] and not fallback.get("report")
                    trace = fallback.get("snapshot") or wait(lambda row: row.get("snapshot"))["snapshot"]
                    assert any(item["kind"] == "box" for item in trace["items"])
                    assert trace["active_flow_title"] == "Changed source"
                    hold.unlink()
                    gate.unlink()
                    finished = wait(lambda row: not row["running"])
                    assert finished.get("report") and not finished.get("error")
                    return
                if stage == 0:
                    opened = call("open", pr=42)
                    previous = Path(env["XDG_STATE_HOME"]) / "code-flow" / "authored-flows-v14"
                    previous.mkdir(parents=True, exist_ok=True)
                    legacy = previous / f"{opened['merge']}-{opened['head']}.partial"
                    old_titles = [f"Entry {i}" for i in range(22)]
                    legacy.write_text(json.dumps({"plan": {"titles": old_titles}}))
                    assert call("resume").get("resuming")
                    fallback = wait(lambda row: row.get("fallback") and row.get("snapshot"))
                    assert not fallback.get("report") and fallback["snapshot"]["items"]
                    assert len(fallback["snapshot"]["overview"]["flows"]) == 2
                    assert json.loads(legacy.read_text())["plan"]["titles"] == old_titles
                    call("stop-flow-generation")
                    wait(lambda row: not row["running"])
                    fail.unlink()
                elif stage == 1:
                    restored = call("resume")
                    assert restored["generation_paused"] and not restored.get("resuming")
                    call("start-flow-generation")
                    first = wait(lambda row: row.get("snapshot"))
                    assert first["snapshot"]["active_flow_title"] == "Prepare the draft"
                    wait(lambda row: (workspace / "native-second-flow-started").exists())
                    assert not (workspace / "native-review-started").exists()
                    # Close with the second path in flight, without pressing Stop.
                else:
                    before = (workspace / "native-flow-requests").read_text().splitlines().count("0")
                    assert call("resume").get("resuming")
                    restored = wait(lambda row: row.get("snapshot"))
                    assert restored["snapshot"]["active_flow_title"] == "Prepare the draft"
                    gate.unlink()
                    finished = wait(lambda row: not row["running"])
                    assert finished.get("report") and not finished.get("error"), finished
                    assert (workspace / "native-flow-requests").read_text().splitlines().count("0") == before
            finally:
                hold.unlink(missing_ok=True)
                process.stdin.close()
                process.wait(timeout=10)


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="code-flow-jobs-") as directory:
        exercise(Path(sys.argv[1]).resolve(), Path(directory))
    with tempfile.TemporaryDirectory(prefix="code-flow-recovery-") as directory:
        recovery(Path(sys.argv[1]).resolve(), Path(directory), "--slow-plan" in sys.argv)
