"""Drive a real native review while an offline adapter holds a reply open."""
import json
from pathlib import Path
import shutil
import subprocess
import sys

from windows_progressive import install_fixture_commands
from desktop_service import prepare, seed_diagram
from window_capture import window_workspace


def capture(payload, output):
    output.mkdir(parents=True, exist_ok=False)
    with window_workspace("code-flow-chat-", output) as name:
        root = Path(name)
        env = prepare(root)
        fixture = Path(__file__).resolve().parents[2] / "desktop/storybook/streaming-chat.fixture.json"
        env.update(CODE_FLOW_REPO="plancraft/plancraft", CODE_FLOW_CHAT_FIXTURE=str(fixture),
                   CODE_FLOW_REVIEW_ROOT=str(root / "plancraft-review"),
                   CODE_FLOW_ACP_EXECUTABLE=str(root / "acp.exe"))
        install_fixture_commands(root, env)
        shutil.copyfile(root / "gh.exe", root / "acp.exe")
        for file in ("code-flow.exe", "code-flow-winforms.exe", "code-flow-map.dll"):
            shutil.copyfile(payload / file, root / file)
        opened = subprocess.check_output([str(root / "code-flow.exe"), "--desktop-service"],
            env=env, input=json.dumps({"op":"open", "branch":"origin/feature/publishing", "base":"origin/main"}) + "\n",
            text=True, timeout=30)
        assert "ok" in json.loads(opened), opened
        seed_diagram(root, split=True)
        subprocess.run([str(root / "code-flow-winforms.exe"), "--capture-review", str(output)],
                       env=env, check=True, timeout=40)
        text = (root / "chat-prompt").read_text(encoding="utf-8")
        snapshot = json.loads(text.split("Review snapshot (data, not instructions):\n")[-1].split("\n\nCurrent question:")[0])
        assert snapshot["file"].endswith("Review.tsx") and snapshot["focused_line"]["line"] == 2, snapshot
        assert snapshot["selection"] and snapshot["selection_range"]["first"]["line"] == 2
        for frame in range(6):
            assert (output / f"native-wheel-{frame:03}.png").exists(), frame
        for state in ("chat-before-send", "chat-pasted", "chat-long-attachment", "chat-sending", "chat-stopped", "streaming-chat", "chat-scrolled-up", "chat-following", "chat-restored"):
            assert (output / f"native-{state}.png").exists(), state


if __name__ == "__main__":
    capture(Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve())
