# Code Flow desktop packages

Download the package for your operating system and CPU from the Desktop workflow artifacts or GitHub Releases. Each archive contains the compiled app and a per-user installer. Install Git, GitHub CLI, and Node.js for the review features that use them. Review chat uses Codex ACP and AI-generated flows use Pi.

| Package | Client and installation |
| --- | --- |
| Linux x64 | GTK. On Ubuntu 24.04, install `libgtk-3-0t64`, then run `bash install-linux.sh`. |
| macOS Apple silicon | AppKit. Install `gtk+3` with Homebrew for the shared Rust host and GTK client, then run `bash install-macos.sh` to create the Finder launcher. |
| Windows x64 | Windows Forms. Install the MSYS2 UCRT64 GTK3 runtime for the shared Rust host and GTK client, then run `.\install-windows.ps1 -GtkPrefix C:\msys64\ucrt64` in PowerShell. Use your actual MSYS2 path. |

The AppKit and Windows Forms clients use the same Rust review service. They can reopen a comparison, navigate flow boxes and changed files, highlight the selected step in a diff, save review approvals, and use the existing ACP review conversation. The **GTK client** button opens the full existing interface for features still missing from the new platform clients.

Install a preview in a separate location to keep your usual app available. The macOS installer accepts a destination ending in `.app`. The Linux installer uses `CODE_FLOW_DESKTOP_ID` and `CODE_FLOW_DESKTOP_NAME`. The Windows installer accepts `-Name` and `-Destination`. Review data and preferences are stored outside the app.

## Builds and releases

The public repository uses standard GitHub-hosted runners to test the Rust workspace and build all three packages. A successful push to `main` publishes a commit-specific preview release. A `vMAJOR.MINOR.PATCH` tag on a commit in `main` publishes a stable release when the tag matches the app version in `Cargo.toml`.

The macOS build uses local ad hoc signing. GitHub Actions can build the artifact without an Apple Developer account. Apple Developer ID signing and notarization are optional distribution steps. macOS may still ask the user to approve a downloaded app using its normal security controls. [GitHub Actions billing](https://docs.github.com/en/actions/concepts/billing-and-usage) · [Apple distribution](https://developer.apple.com/macos/distribution)

## Desktop updates

Packaged installations check GitHub for a newer stable release at startup. When one is available, **Install Code Flow** verifies the archive checksum and uses GitHub CLI to verify the build attestation from the tagged Desktop workflow. The app stages the update before exiting, replaces the platform executables, and relaunches. The installer preserves launch settings and review data. Prereleases and local source builds stay outside this update channel.

The first update requires an installed package from this workflow and a subsequently published stable version. Updates require `curl`, `tar`, and a GitHub CLI version with `gh attestation verify`. If staging fails, the current app stays open. If the swap fails after closing the app, see `update.log` next to the executable. [GitHub artifact attestations](https://docs.github.com/en/actions/how-tos/secure-your-work/use-artifact-attestations/use-artifact-attestations)

## Plancraft preview screenshots

Install Playwright and its Chromium browser in the preview subdirectory of Code Flow’s state directory. The default directory is `~/.local/state/code-flow/preview`, and `XDG_STATE_HOME` overrides `~/.local/state`. From the preview directory, run `npm install playwright` and `npx playwright install chromium` (use `npm.cmd` and `npx.cmd` on Windows).

Open a Plancraft PR flow and select **Preview…**. Use **Find preview setup** to check the required test account, country, flags, and test data. Enter the preview’s `/app/…` page path. **Sign in and capture** opens the dedicated preview browser so you can sign in with a test account. Subsequent captures reuse that browser session.
