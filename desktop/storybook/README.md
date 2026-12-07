# Desktop Storybook and Windows render preview

Storybook is the shared visual reference for native clients. The [native client review specification](../../docs/native-client-spec.md) defines behavior and the checks each implementation needs to pass.

The Windows preview uses Direct3D 11 and a DXGI flip-discard swap chain to present the map and diff. Direct2D draws the scene and DirectWrite lays out text. The map uses a camera transform for pan and zoom, reuses text layouts, and skips offscreen cards and connections. The diff prepares visible lines on demand. Git, review order, approvals, syntax tokens, and chat continue to use Rust.

## Storybook

From the repository root, run `npm --prefix desktop/storybook ci`, then `npm --prefix desktop/storybook run storybook`. It includes the source selector, dashboard, PR overview, progress, map, code, sidebar tabs, notifications, and dialogs. The map colors and dimensions come from `tokens.json`. The Windows build generates its palette from those same tokens.

Run `npm --prefix desktop/storybook run build` to produce the static site. Run `npm --prefix desktop/storybook run capture -- OUTPUT` to capture every story using Playwright Chromium. Set `CODE_FLOW_CHROMIUM` to an existing Chromium-based browser executable to use that browser, or install Playwright Chromium with `npx playwright install chromium` from the Storybook directory.

## Native comparisons

The Desktop workflow captures light and dark map cards, an approved card, a connected and zoomed-out map, a focused diff, and a diff with a text selection. The fixture uses the same renderer as the Windows client. It also checks hit-testing before and after zooming and panning. The workflow uploads side-by-side screenshots and difference images as `windows-visual-comparisons`. Chromium and DirectWrite antialias text differently, so the comparisons allow small differences in individual pixels. Inspect both captures before accepting a new native component.

The Windows client keeps its native list and text views available for keyboard and assistive-technology access. Use the same Storybook fixtures for each client and record real interactions separately from screenshot captures. See the [parity checklist](../../docs/native-parity.md).

The macOS package reuses `review-ui.js`, `review.css`, and `tokens.json`. Its build embeds these assets locally. The installed fixture and recording commands are in the [parity checklist](../../docs/native-parity.md#macos-packaged-fixture).

In the Windows developer shell, set `CODE_FLOW_NATIVE_CAPTURES` to an existing output directory and run `bash scripts/package-desktop.sh windows-x64` to capture the fixed native fixtures while packaging. To repeat the local camera benchmark, compile `desktop/windows/map-renderer-visual.cpp` against the renderer DLL and run the visual executable with an output directory followed by `--benchmark`. The benchmark creates a visible window, pans a scene of 576 cards, and reports frame times including presentation. To set the backbuffer size, add the width and height after `--benchmark`, for example `--benchmark 3840 2160`.


## Full review windows

The Desktop workflow also opens the actual Windows package with an offline fixture and captures the entire client area at 1920 × 1009, plus the open chat at 3840 × 2160. The shared fixture covers the review, grouped evidence selection, dark theme, dashboard, overview, changed files, all four sidebar tabs, revision notice, shortcuts, definition and proposed edits. The native capture draws the window controls offscreen and composites the actual Direct3D frames for the map and diff.

Run `python tests/visual/windows_full_window.py STORYBOOK_CAPTURES OUTPUT --package dist/code-flow-windows-x64.zip` from the repository root with Pillow and the Windows package runtime installed. Examine the complete window and the header comparison before accepting visual changes. The workflow uploads the pairs and difference images.
