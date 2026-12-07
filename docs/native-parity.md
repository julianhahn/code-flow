# Native parity checklist

A package can build and open while its client still has gaps. Use this checklist for each native client and each feature in a proposed release.

| Review journey | Storybook fixtures | Verify in the installed client |
| --- | --- | --- |
| Start and find work | Startup loading, PR finder, PR history | Search by number, title and branch, dismiss suggestions, and resume a cached review from Home. |
| Read the PR and enter the review | PR overview in light and dark, folders, generating | Check the title, purpose, change counts, and the paths into the flow and diff map. |
| Read and navigate | Review, connected map, zoomed-out map, code options, diff search, definition | Walk forward and backward across steps, boxes, evidence, and flow boundaries. Try zoom, pan, text selection, and definition jumps. |
| Approve and track progress | Approved map card, grouped evidence, review footer | Approve, advance, undo, and mark files viewed. Check that status survives reopening the same revision. |
| Use the workspace | Sidebar, divider in both directions, 4K sidebar and divider | Drag the divider in both directions, move between displays, and confirm the map, code, and toolbars stay aligned. |
| Ask the agent and use review tools | PR review draft, Chat, Files, Conversations, Notes, edit | Open the draft without sending, change it, send, inspect the response and proposed edit using a fixture, and check note persistence. |
| Handle changed revisions | Refresh notice | Choose Later and Refresh now. Verify the review place and when the notice returns. |

## Evidence required per platform

1. Inspect the Storybook story before changing the client. Update the story when the intended appearance or behavior changes.
2. Compare native and Storybook captures with the same fixture, theme, viewport and state. Inspect both images at 1080p and a high-density or 4K size.
3. Use the actual feature and record the interaction. Inspect the recording for readability, clear controls and feedback, incorrect navigation, and unexpected changes. For motion, inspect consecutive frames and verify that the intended control moved.
4. Save the tested revision, client, display, scenario, images, recording, and any issues with the validation result. Fix issues and repeat the affected checks before marking parity.
5. Run Rust tests and packaged startup checks on all three platforms. Keep a candidate on its branch while required UI evidence is missing.

## Current coverage boundaries

- **Windows:** The CI suite compares real WinForms and GPU renders with Storybook. Fixture captures cover static and selected interaction states. Visible recordings are a separate check.
- **macOS:** AppKit currently has a native file/step list and code pane. It still needs the Storybook flow map, PR overview workspace, and full comparison and interaction captures.
- **Linux:** The GTK client uses the shared Rust review model. Its existing visual tests cover the GTK layout and motion. Full-window comparisons to the current Storybook and a complete interaction record are still needed.

Use [Storybook](../desktop/storybook/README.md) to reproduce visual references and the [desktop workflow](../.github/workflows/desktop.yml) for build, test and package checks.
