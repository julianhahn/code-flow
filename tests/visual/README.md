# Visual regression

Run `tests/visual/run.sh` from a checkout with Docker running. On macOS and Linux the runner builds the Rust executable, starts a private 96-DPI X11 display, and drives the production window with mouse and keyboard input. The capture container has networking disabled. A disposable home contains a separate real Git clone and an offline GitHub fixture for PR #42. GitHub metadata, discussions and Pi replies come from deterministic fixture commands.

The PNGs in `goldens/` came from the Python/GTK app at commit `0d6518bb2a6ea4fd715c84f253a8c6529f987b81`. The suite checks the entire window for each interaction. At four intermediate positions during a held middle drag, the suite locates the selected card's painted blue border and checks that it follows the pointer on both axes. A single differing pixel fails the suite. The two 115% flow-viewer captures allow one RGB level of rounding from bilinear interpolation. The suite also fails on an unexpected window size, missing golden or missing scenario.

The comparison adds a checked-in image of the Light mode control to the legacy reference for each main window. The appearance scenario switches an open diff, checks its added and deleted lines, restarts into the flow viewer with the saved light palette, then switches back at 115% zoom. It saves both light windows alongside the comparison images.

Actual screenshots and red difference overlays are written under `target/visual/compare/`. Running `tests/visual/run.sh check-legacy` replays the same scenario against the immutable previous version and verifies the reference images. `tests/visual/run.sh record-legacy` can regenerate goldens only from that Git revision.

The suite covers first-run shortcuts, dashboard, PR overview, diff map, two-axis middle drag, fit all, hidden specs, arrow-key selection, viewed cards, search, file list, saved notes, conversations, the hidden sidebar, reopened review state, a Pi RPC exchange, expanded and hidden conversations, fuzzy branch selection, branch-only overview and dirty-checkout errors. The standalone evidence viewer is checked at its initial zoom, after wheel zoom, after WASD pan, in diff overview mode and with a file patch open.

For a second comparison on the native macOS Quartz backend, see the [macOS visual test](native/README.md).

## Measure a live Review by flow

The opt-in `app::live::review_by_flow` test uses the native review window, a dedicated review clone, GitHub and the configured Pi provider (real requests). Set `CODE_FLOW_BENCH_PR` to an authorized PR number, `CODE_FLOW_BENCH_OUTPUT` to a screenshot directory and `XDG_STATE_HOME` to a fresh benchmark directory for a cold run. Keep the Pi model and effort the same for comparisons. With a visible desktop and the app's normal launcher environment, run:

```sh
cargo test --release --locked --bin code-flow app::live::review_by_flow -- --exact --ignored --nocapture --test-threads=1
```

The clock starts at the **Review by flow** button, including checkout. The test opens a source statement and verifies that later publications keep the same canvas and selection. `DESKTOP_BENCH` reports first-diagram and completion times; the same log contains Pi’s usage counters. The `first` and `ready` PNGs are captures of the GTK window, not simulated diagrams.

## Map navigation and Viewed

Run `tests/visual/run.sh navigation` for the focused desktop test. The default comparison also runs it. It builds a temporary Git review with 123 aliased files in four populated columns and 26 saved Viewed markers. The fixture preserves folder depth, card widths, patch heights and file ordering from the reported review.

The test sends native X11 mouse and key events. After each step it reads the displayed filename and full breadcrumb from GTK accessibility, finds that card’s screen bounds, and checks the blue selection border in the window pixels. It follows and reverses the same row across all four columns at Fit all, at 100% after Ctrl+double-clicking, and after a two-axis drag. It also double-clicks a word on an off-center diff, checks the selected text and viewport, then Ctrl+double-clicks the same word to center the card. It checks the four outer boundaries and the camera position when an arrow has no neighbor.

Viewed cases cover keyboard V, the sticky control and a different card’s checkbox. They verify skipped viewed or filtered files, staying on the final file, unmarking, and quick successive V and Shift+Left inputs. Per-step captures and failures are written under `target/visual/navigation/`. Expected file identities come from the fixture. Golden recording continues to use the immutable pre-rewrite revision.

## Camera motion

Run `tests/visual/run.sh motion` to measure pans and zooms on the 123-file review. The default comparison runs this test too. It launches the production app twice in isolated homes, once with GTK animations enabled and once with reduced motion.

At reading zoom the test sends Shift+arrows and samples the selected card’s painted border from X11 throughout the movement. It checks intermediate positions, monotonic travel, the 40% viewport distance on both axes, rapid repeats and reversals, interruption by a selection change, and the scroll limits at the lower right corner. With reduced motion the border must reach the same endpoints directly.

The zoom test holds Control over an off-center card, scrolls out, reverses, then sends more wheel events while the replacement GTK layout is being prepared. The card must resize before the burst ends, keep its position under the pointer and remain visible through the switch back to interactive widgets. The test also drives the toolbar, clicks filenames during and after zoom, and compares rapid navigation, Viewed and pan inputs during zoom with their settled equivalents.

`target/visual/motion/` contains timestamped input and painted bounds in `timings.json` and contact sheets sampled from the real window. Checks use observed geometry and settled state so they do not require an exact frame rate.

## Map + Code layout

The offline desktop fixture checks that the code pane stays wider than the map with the sidebar open, follows the selected step and offers box approval and file review actions. It saves native screenshots in both sidebar states.

```sh
XDG_STATE_HOME="$(mktemp -d)" CODE_FLOW_BENCH_OUTPUT="$PWD/target/map-and-code" \
  cargo test --release --locked --bin code-flow app::live::map_and_code_keeps_the_action_with_its_diff -- --exact --ignored
```

## Return lanes

Run the focused check before and after touching map routing. Install the Storybook dependencies and Playwright Chromium as for the other visual checks. Use Python 3 with Pillow, Node.js and FFmpeg with libx264 on the command path. From the repository root, give each run a fresh output directory and the Windows x64 DLL under test.

```sh
python tests/visual/return_lanes.py target/lanes/before --dll path/to/current/code-flow-map.dll
python tests/visual/return_lanes.py target/lanes/after --dll path/to/candidate/code-flow-map.dll
```

The runner rebuilds eight Storybook references from the shared fixture and loads the renderer into a hidden test window. It records both themes at every integer zoom from 100% down to 85%. These videos replay sampled renderer output. They cannot establish live animation timing. Check the actual window and the progressive review recording separately.

Inspect the side-by-side PNGs, local crops and all four MP4s. The report records the DLL hash and measured pixel bands. Each sampled frame must show three separate return captions, rails and arrow ports in the reserved areas. With a neighboring column present the captions must retain at least 97% of the isolated text ink at the same scale and theme. An incomplete run or any nonzero exit blocks sign-off. On failure, identify which measurement changed, correct the implementation and rerun in a new directory. Preserve the regression, component and agreed ADR. Never adjust thresholds merely to match the output.

On macOS, Linux or Windows, replay a copied capture directory with the original references. The replay verifies the supplied frames only. Native macOS and Linux rendering require their own platform captures.

```sh
python tests/visual/return_lanes.py target/lanes/replay --native target/lanes/before --storybook target/lanes/before/storybook
```

## Saved Windows review replay

Use this additional local check when a realistic comparison with a completed automatic review is available. The first directory is the normal installation with its launcher settings. The second contains the Windows client, map DLL and service under test. Choose a new private output directory. The script copies the review caches into temporary state and omits the original positions, approvals, credentials and chat history. It uses the configured local checkout and GitHub identity to resume the last PR. The checkout needs to match the saved comparison.

```sh
python tests/visual/windows_saved_review.py path/to/install path/to/payload target/private-replay
ffmpeg -framerate 6 -i target/private-replay/native-saved-frame-%03d.png -vf "pad=ceil(iw/2)*2:ceil(ih/2)*2" -c:v libx264 -pix_fmt yuv420p target/private-replay/review.mp4
```

Check the plan and picker order, follow every mapped finding to the expected group, node, source and step, and inspect transitions and sidebar legibility. The video replays sampled frames. Do not infer input latency from playback speed. Keep captures local because they can contain source and review text. Use the offline service tests on all platforms and the corresponding native client's capture harness for its own rendering.

## Streaming Windows Chat

The full-window check runs `python tests/visual/windows_chat.py <payload> <new-output-directory>` with an isolated clone and a local read-only ACP fixture. Replay the `native-chat-frame-*.png` sequence. Check that the selected line stays on the user message through navigation and history reload, Stop retains the partial reply, and scrolling up pauses following until the bottom is reached. The fixture uses explicit gates and measures no live model latency.

For Windows software-only captures set `CODE_FLOW_TEST_WARP=1` in the test process. This skips the hardware device attempt. Check folder navigation through Down, Right, the bottom boundary and Left in the folder-frame recording.

Set `CODE_FLOW_LEFT_MONITOR=1` for a Windows launch on the leftmost monitor. Normal capture windows are transparent in that mode. Presented resize tests require an interactive display.

### Windows taskbar

At 100% desktop scale, launch Code Flow from the installed Start shortcut. Capture the running button including the full 48px taskbar height, without adjacent buttons. Run `python tests/visual/taskbar_icon.py <storybook>/code-flow-review--windows-taskbar-icon.png <button.png>` before and after a restart. A successful WM_GETICON check alone does not establish shell parity.
