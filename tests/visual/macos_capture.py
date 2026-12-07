"""Capture AppKit's complete native window with the common offline fixture."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from desktop_service import prepare, seed_diagram


def capture(app, output):
    executables = app.resolve() / "Contents" / "MacOS"
    output = output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="code-flow-appkit-") as directory:
        root = Path(directory)
        env = prepare(root)
        env.update(
            CODE_FLOW_CAPTURE_DIR=str(output),
            CODE_FLOW_REPO="plancraft/plancraft",
            CODE_FLOW_REVIEW_ROOT=str(root / "plancraft-review"),
        )
        opened = subprocess.run(
            [executables / "code-flow-native", "--desktop-service"],
            input=json.dumps({"op": "open", "branch": "origin/feature/publishing", "base": "origin/main"}) + "\n",
            capture_output=True, check=True, text=True, timeout=60, env=env,
        )
        assert "ok" in json.loads(opened.stdout), opened.stdout
        seed_diagram(root)
        subprocess.run([executables / "code-flow-appkit"], env=env, check=True, timeout=30)
        for state in ("startup", "review", "step", "sidebar"):
            file = output / f"native-{state}.png"
            assert file.stat().st_size > 1000, f"Missing AppKit capture: {file}"


if __name__ == "__main__":
    capture(Path(sys.argv[1]), Path(sys.argv[2]))
