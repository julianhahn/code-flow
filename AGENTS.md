# Code Flow instructions

## Check main at the start of every session

Before making changes, run `git fetch origin main` and check how the active branch compares with `origin/main`. Start new work from the fetched main. For existing work, incorporate upstream changes while preserving local commits and uncommitted edits. If the fetch fails, report that main's freshness could not be verified.

## Required workflow for every change

Apply this workflow at the start of every change, in every session. Cover each affected action and each supported input route with a regression test that exercises the control and checks the outcome. Include adjacent actions and background activity that could interfere. See [ADR 0013](docs/adr/0013-verification-loop.md).

1. For a UI change, create or update the [Storybook reference](desktop/storybook) first. Check related pages, shared components, and interaction states for changes they also need.
2. For a decision change, review the [architecture decision records](docs/adr/README.md) first. Update the relevant ADR or add one, then check the other ADRs for conflicting guidance and reconcile it.
3. Start native client implementation only after completing the applicable Storybook and ADR updates. Open the updated client, exercise the affected interactions, capture a short video, and watch it back against the Storybook reference and ADRs. Fix gaps and repeat the loop until the result meets both.
4. For every native UI change, check the visual harness covers the reported screen, its realistic data, and the interaction that exposes the issue. If coverage is missing, add a regression case before changing native code and confirm it detects the original problem when the old build is available. Use the same fixture, viewport, theme, and selection in Storybook and the native client. Check the full screen and the affected region, and inspect the recording during the transition as well as after it settles. A passing harness run only verifies the states it exercises.
5. Keep each reproduced visual failure as a shared Storybook case and a targeted regression check. After troubleshooting, reconcile its component and ADR, rerun the failing case and the surrounding workflow, and inspect both recordings. For map routing run the [return lanes check](tests/visual/README.md#return-lanes). Never count skipped or missing captures as a pass.

## Shared Rust core

- Put reusable review models, deterministic rules, controller decisions, and model-output validation in `crates/core`. Keep that crate free of GUI toolkits and platform APIs.
- Let clients render state and map native input to shared actions. Put Git, filesystem, network, agent-process, and desktop integration behind host adapters.
- Preserve flow data formats and approval semantics across clients. Test a shared rule in Rust and exercise its normal entry point in a client when needed.
- Build and test the workspace on Linux, macOS, and Windows before publishing desktop packages. Keep preview builds distinct from stable releases.

## macOS and Linux are both required

Every feature, fix, setup step, and instruction must work on both macOS and Linux.
Do not treat either platform as an afterthought.

- Read files and settings without assuming an operating system. Use `Path.home()`, environment variables, and path helpers. Never hard-code a user's home directory or a Linux-only executable path.
- Use the current Python interpreter (`sys.executable`) for Python child processes. Find other commands through the configured command search path.
- Use the same Pi settings directory, default model, and default thinking level as the user's Pi setup. Do not hard-code model names or effort levels.
- Desktop launches and terminal launches must use the same settings. Carry required environment settings into desktop launchers explicitly.
- Keep shared behavior platform-independent. If an OS-specific step is necessary, isolate it and document the equivalent path for the other OS.
- Add regression tests for changed behavior. Test on both platforms when available. If only one platform was tested, say so; do not claim the other passed.

Protect the main source checkout on both platforms. Reviews use a separate clone, not the main checkout or a linked worktree.

## Restart after installing an update

After installing a Code Flow update, close any running instance gracefully and launch the updated app with the normal desktop launcher. Verify that the Review window appears and leave it open for the user.

## Review UI changes visually

Before changing an existing screen, capture or inspect a screenshot of the current UI. After changing it, capture and inspect fresh screenshots of the normal and affected interaction states. Check layout, labels, and control shape against the user’s request, and refine the UI before handing it back.

For the Windows client, compare full-window Storybook and native screenshots with the same fixture, viewport, theme, and sidebar state before marking a screen complete. Component comparisons alone do not verify the layout of a screen.

For each UI change, record the affected interaction before and after the change when a baseline is available. Watch the recording, fix any visible issues, and repeat the check before handing over the build. Match the reported theme, layout, and interaction. For paint and resize bugs, record the displayed window and check the affected control during the transition as well as after it settles. A screenshot composed offscreen cannot verify the displayed frame.

Read the relevant [architecture decision records](docs/adr/README.md) before changing review navigation, FlowGen, or Chat. For native UI work, use the [design reference and comparison protocol](docs/review-design-reference.md) to identify the matching Storybook state and the transition to test.
