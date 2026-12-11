# 0008. Keep the selected source beside the flow map

**Status** Accepted

**Date** 2026-12-11

## Decision

- Open the Windows review app maximized in a normal desktop window.
- Put the selected step and changed-line preview in the middle pane beside the flow map. Show surrounding pinned source for unchanged anchors and keep the path to the full file diff available.
- Keep automatic PR findings inline in the Chat sidebar. Follow linked findings to their flow and source in the middle pane. The separate Flow details dialog contains the selected flow title and summary.
- Remove the Map options button and dialog from the review workspace. Keep ordinary flow navigation, zoom, fit, and list controls available.

## Verification

Compare Window Fixture Review and Window Fixture Linked Findings with the native workspace. Record opening a linked finding, checking its selected line and surrounding source, opening Flow details, and toggling the sidebar. Verify the normal window opens maximized and the map toolbar matches the reference.
