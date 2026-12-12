"""Replay a completed local review without touching its approvals, chat or saved position."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
from window_capture import window_workspace


def capture(installed, payload, output):
    env = dict(os.environ)
    env.update(json.loads((installed / "environment.json").read_text(encoding="utf-8-sig")))
    source = Path(env["XDG_STATE_HOME"]) / "code-flow"
    output.mkdir(parents=True, exist_ok=False)
    with window_workspace("code-flow-saved-", output) as directory:
        root = Path(directory)
        state = root / "state" / "code-flow"
        state.mkdir(parents=True)
        for folder in ("review-cache-v1", "pr-review-reports", "pr-overviews-v2"):
            shutil.copytree(source / folder, state / folder, ignore=shutil.ignore_patterns("*.lock"))
        shutil.copyfile(source / "last-review.json", state / "last-review.json")
        for name in ("code-flow.exe", "code-flow-winforms.exe", "code-flow-map.dll"):
            shutil.copyfile(payload / name, root / name)
        env.update(XDG_STATE_HOME=str(state.parent), CODE_FLOW_CAPTURE_ISOLATED="1")
        subprocess.run([str(root / "code-flow-winforms.exe"), "--capture-review",
                        str(output), "--capture-saved-review"], cwd=root, env=env, timeout=100, check=True)
        if not (output / "native-saved-flow-0.png").is_file():
            raise AssertionError("Missing saved diagram capture")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("installed", type=Path)
    parser.add_argument("payload", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    capture(args.installed.resolve(), args.payload.resolve(), args.output.resolve())
