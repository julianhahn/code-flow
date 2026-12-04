# Code Flow desktop packages

Download and extract the package for your operating system and CPU. The archive includes the compiled app and its installer. You can install it without a Rust compiler. Install Git, GitHub CLI, and Node.js for the desktop features that use them. The review chat uses Codex ACP and AI-generated flows use Pi.

| Package | Runtime and install command |
| --- | --- |
| Linux x64 | On Ubuntu 24.04, install `libgtk-3-0t64`, then run `bash install-linux.sh`. |
| macOS Apple silicon | Install `gtk+3` with Homebrew, then run `bash install-macos.sh` to create the Finder launcher. |
| Windows x64 | Install the MSYS2 UCRT64 GTK3 runtime, then run `.\install-windows.ps1 -GtkPrefix C:\msys64\ucrt64` in PowerShell. Use your actual MSYS2 path. |

Use your existing per-user install paths for review data and configuration. The Linux and macOS installers refuse to replace an existing app. The Windows installer requires the app to be closed before it can replace the executable.

## Builds and releases

GitHub Actions runs the Rust workspace tests and builds all three packages on pull requests and pushes to `main`. Every successful `main` build publishes a commit-specific preview release. A `vMAJOR.MINOR.PATCH` tag on a commit in `main` publishes a stable release when the tag matches the app version in `Cargo.toml`. Preview builds do not change the latest stable release.

The public repository can use standard GitHub-hosted runners at no charge. The current packages use the GTK desktop client on each platform and rely on the platform GTK runtime. macOS Developer ID signing and notarization require an Apple Developer Program account. Windows signing is a separate distribution decision. [GitHub Actions billing](https://docs.github.com/en/actions/concepts/billing-and-usage) · [Apple Developer ID](https://developer.apple.com/developer-id/) · [Windows code signing](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options)

## Native clients and local updates

The shared Rust crate owns repeatable review behavior. Separate platform clients can call the core through a small client-facing API. Keep OS launchers, Git and agent execution, and UI rendering at the edges. Porting the current GTK shell to three platform-specific UIs is a separate step.

For in-app updates, use the latest stable GitHub Release by default. Compare its version to the running build and select the asset for the current OS and architecture. The platform installer should verify a trusted package, stage it before closing the current app, preserve the user's review data, and atomically replace or roll back the executable. Verify the app can relaunch and keep the previous version recoverable. The current archives support manual installation. One-click app replacement requires that installer contract on each platform.
