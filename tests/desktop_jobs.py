"""Exercise background Home, progressive diagrams and linked findings through the desktop protocol."""
import json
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

            call("open", pr=42)
            overview = wait("pr-overview-status", lambda x: not x["running"])
            assert overview["overview"]["paths"] == [{"from": "Check the draft", "to": "Publish the document"}]
            assert call("start-flow-generation")["running"]
            first = wait("flow-generation-status", lambda x: x.get("snapshot") is not None)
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
        finally:
            gate.unlink(missing_ok=True)
            process.stdin.close()
            process.wait(timeout=10)


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="code-flow-jobs-") as directory:
        exercise(Path(sys.argv[1]).resolve(), Path(directory))
