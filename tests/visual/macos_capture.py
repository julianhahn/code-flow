"""Exercise and capture the installed macOS review with the shared Windows fixture."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from desktop_service import prepare, seed_diagram
from pr_28118 import prepare_pr_28118


def exercise(app: Path, record: bool, captures: Path | None, stress: bool, wide: bool) -> None:
    with tempfile.TemporaryDirectory(prefix="code-flow-macos-review-") as directory:
        workspace = Path(directory)
        env = prepare_pr_28118(workspace) if stress else prepare(workspace)
        env.update(
            CODE_FLOW_REPO="plancraft/plancraft",
            CODE_FLOW_REVIEW_ROOT=str(workspace / "plancraft-review"),
            CODE_FLOW_WINDOW_TITLE="Code Flow Review Fixture",
            CODE_FLOW_MACOS_REVIEW_FIXTURE="1",
            CODE_FLOW_MACOS_RECORDING="1" if record else "0",
            VISUAL_DISCUSSIONS="1",
            CODE_FLOW_ACP_EXECUTABLE=str(Path(__file__).with_name("commands") / "codex-acp"),
            CODE_FLOW_MACOS_WIDE="1" if wide else "0",
            CODE_FLOW_MACOS_STRESS="1" if stress else "0",
        )
        if env.get("CODE_FLOW_MACOS_TEST_DEFINITION") == "1":
            command_dir = workspace / "commands"
            command_dir.mkdir()
            editor = command_dir / "zed"
            editor.write_text(
                "#!/usr/bin/env python3\n"
                "import os, sys\nfrom pathlib import Path\n"
                "Path(os.environ['CODE_FLOW_ZED_RESULT']).write_text('\\n'.join(sys.argv[1:]), encoding='utf-8')\n",
                encoding="utf-8",
            )
            editor.chmod(0o755)
            env["CODE_FLOW_ZED_RESULT"] = str(workspace / "zed-args.txt")
            env["PATH"] = str(command_dir) + os.pathsep + env["PATH"]
        if captures is not None:
            captures.mkdir(parents=True, exist_ok=True)
            env["CODE_FLOW_MACOS_CAPTURE_DIR"] = str(captures.resolve())
        executables = app.resolve() / "Contents" / "MacOS"
        launcher = executables / "code-flow-appkit"
        host = executables / "code-flow-native"

        def service(*requests):
            reply = subprocess.run(
                [str(host), "--desktop-service"],
                input="".join(json.dumps(message) + "\n" for message in requests),
                env=env, text=True, capture_output=True, check=True, timeout=30,
            )
            return [json.loads(line)["ok"] for line in reply.stdout.splitlines()]

        if stress:
            service({"op": "open", "pr": 28118})
            subprocess.run([str(launcher), "--desktop-smoke"], env=env, check=True, timeout=75)
            return
        source = workspace / "source"

        def git(*args):
            return subprocess.check_output(["git", "-C", str(source), *args], env=env, text=True).strip()

        git("switch", "-c", "fixture-next", "feature/publishing")
        changed = source / "pkgs" / "docs-worker" / "src" / "publish.ts"
        with changed.open("a", encoding="utf-8") as file:
            file.write("export const publicationMessage = publish() ? 'Published' : 'Draft';\n")
        git("add", str(changed))
        git("commit", "-m", "Describe the published state")
        metadata = json.loads((workspace / "pr.json").read_text(encoding="utf-8"))
        metadata["headRefOid"] = git("rev-parse", "HEAD")
        (workspace / "pr-next.json").write_text(json.dumps(metadata), encoding="utf-8")
        git("switch", "main")
        service({"op": "open", "branch": "origin/feature/publishing", "base": "origin/main"})
        seed_diagram(workspace)
        service({"op": "resume"}, {"op": "approve", "index": 0, "value": True}, {"op": "select", "index": 0})
        state = workspace / "state" / "code-flow"
        comparison, = (state / "review-cache-v1").glob("*/diff.json")
        scope = json.loads(comparison.read_text(encoding="utf-8"))["scope"]
        conversation = state / "chats" / hashlib.sha256(scope.encode()).hexdigest()
        conversation.mkdir(parents=True)
        messages = [
            {"role": "user", "text": "What changes when the document is ready?"},
            {"role": "assistant", "text": "**The publish button** appears after the controls open.\n\n"
                                         "| Step | Result |\n| --- | --- |\n| Open | Show the button |"},
        ]
        (conversation / "conversation.jsonl").write_text(
            "".join(json.dumps(message) + "\n" for message in messages), encoding="utf-8")
        service({"op": "open", "pr": 42})
        pr_cache, = [entry for entry in (state / "review-cache-v1").glob("*/diff.json") if entry != comparison]
        pr_cache.with_name("view.json").write_bytes(comparison.with_name("view.json").read_bytes())
        service({"op": "open", "branch": "origin/feature/publishing", "base": "origin/main"})
        subprocess.run([str(launcher), "--desktop-smoke"], env=env, check=True, timeout=75)
        board, = service({"op": "open", "branch": "origin/feature/publishing", "base": "origin/main"})
        assert board["approved"] == 2, "The native review approval did not persist after exit."
        _, notes = service({"op": "open", "pr": 42}, {"op": "notes"})
        assert notes["text"] == "Confirm publish state ✓" and notes["spans"] == [["bold", 8, 15]], notes
        if env.get("CODE_FLOW_MACOS_TEST_DEFINITION") == "1":
            root = (workspace / "plancraft-review").resolve()
            editor_args = (workspace / "zed-args.txt").read_text(encoding="utf-8").splitlines()
            assert editor_args[0] == str(root), editor_args
            assert editor_args[1].startswith(str(root / "pkgs/docs-worker/src/publish.ts") + ":1:"), editor_args


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("app", type=Path)
    parser.add_argument("output", nargs="?", type=Path, help="save full-window captures at the Storybook viewport")
    parser.add_argument("--record", action="store_true", help="pause between actions for window capture")
    parser.add_argument("--wide", action="store_true", help="capture at 3840 × 2160")
    parser.add_argument("--stress", action="store_true", help="exercise the 123-file review and measure camera updates")
    args = parser.parse_args()
    exercise(args.app, args.record, args.output, args.stress, args.wide)
