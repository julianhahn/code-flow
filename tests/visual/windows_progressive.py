"""Run and record the Windows progressive review workflow against offline GitHub and Pi."""
import os
import shutil
import subprocess
import sys
from window_capture import window_workspace
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from desktop_service import prepare

SHIM = r"""
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
static class FixtureCommand {
    static int Main(string[] args) {
        string name = Path.GetFileNameWithoutExtension(Environment.GetCommandLineArgs()[0]);
        if (name == "zed") {
            File.WriteAllLines(Path.Combine(Environment.GetEnvironmentVariable("HOME"), "zed-args"), args);
            return 0;
        }
        Func<string, string> quote = text => "\"" + text.Replace("\"", "\\\"") + "\"";
        string script = Path.Combine(Environment.GetEnvironmentVariable("CODE_FLOW_FIXTURE_COMMANDS"), name);
        var info = new ProcessStartInfo(Environment.GetEnvironmentVariable("CODE_FLOW_FIXTURE_PYTHON"),
            quote(script) + " " + string.Join(" ", args.Select(quote))) { UseShellExecute = false };
        using (var child = Process.Start(info)) { child.WaitForExit(); return child.ExitCode; }
    }
}
"""


def install_fixture_commands(workspace, env):
    env.update(USERPROFILE=env["HOME"], CODE_FLOW_FIXTURE_PYTHON=sys.executable,
               CODE_FLOW_FIXTURE_COMMANDS=str(Path(__file__).resolve().parent / "commands"))
    env["PATH"] = str(workspace) + os.pathsep + env["PATH"]
    source = workspace / "FixtureCommand.cs"
    source.write_text(SHIM, encoding="utf-8")
    compiler = Path(os.environ["SystemRoot"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    subprocess.run([str(compiler), "/nologo", f"/out:{workspace / 'gh.exe'}", str(source)],
                   check=True, timeout=30)
    shutil.copyfile(workspace / "gh.exe", workspace / "pi.exe")


def capture(payload, output):
    with window_workspace("code-flow-progressive-window-", output) as name:
        workspace = Path(name)
        env = prepare(workspace, trace=True)
        env.update(CODE_FLOW_REPO="plancraft/plancraft", CODE_FLOW_NATIVE_PROGRESSIVE_FIXTURE="1",
                   CODE_FLOW_REVIEW_ROOT=str(workspace / "plancraft-review"),
                   CODE_FLOW_INBOX_FIXTURE=str(Path(__file__).resolve().parents[2] / "desktop/storybook/review-inbox.fixture.json"))
        (workspace / "native-hold-second-flow").touch()
        for filename in ["code-flow.exe", "code-flow-winforms.exe", "code-flow-map.dll"]:
            shutil.copyfile(payload / filename, workspace / filename)
        install_fixture_commands(workspace, env)
        subprocess.run([str(workspace / "code-flow-winforms.exe"), "--capture-review",
                        str(output), "--capture-progressive-review"], env=env, check=True, timeout=46)
        for state in ("long-explanation-laptop", "long-description-end", "long-overview", "long-overview-dark", "review-goals", "review-goals-open", "author-inbox", "dark-stack", "dark-stack-filtered", "dark-stack-restored", "filtered-stack-goal", "inbox-filtered", "inbox-first-frame", "inbox-loading", "inbox-partial", "personal-prs", "pr-flow-plan", "pr-flow-plan-complete", "first-flow-while-generating", "automatic-findings", "linked-finding", "widened-findings-sidebar-dark"):
            assert (output / f"native-{state}.png").is_file(), state
        # Each route gets a fresh window so the previous selection cannot satisfy the assertion.
        env.pop("CODE_FLOW_INBOX_FIXTURE")
        for action in ("title", "enter", "double-click"):
            folder = output / action
            env["CODE_FLOW_OPEN_ACTION"] = action
            subprocess.run([str(workspace / "code-flow-winforms.exe"), "--capture-review",
                            str(folder), "--capture-progressive-review"], env=env, check=True, timeout=46)
            assert (folder / f"native-opened-{action}.png").exists(), action


if __name__ == "__main__":
    capture(Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve())
