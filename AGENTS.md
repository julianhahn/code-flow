# Code Flow instructions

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

## Native client product reference

Use the [native client review specification](docs/native-client-spec.md) for shared behavior and [Storybook](desktop/storybook/README.md) for components, views, and visual states. Update both references when a product decision changes. Compare full-window captures for each native client. Exercise the feature from its normal entry point and record the real interaction for every changed feature on each supported client. Inspect the video for visual clarity, discoverability, and behavior, and inspect consecutive frames for motion. Document the fixture, platform, viewport, screenshots, recording, and any gaps. Resolve issues and repeat the check before marking a feature complete or promoting a client to main.
