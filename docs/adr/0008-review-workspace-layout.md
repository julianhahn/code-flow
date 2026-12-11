# 0008. Keep the selected source beside the flow map

**Status** Accepted

**Date** 2026-12-11

## Decision

- Open the Windows review app maximized in a normal desktop window.
- Put the selected step and changed-line preview in the middle pane beside the flow map. Show surrounding pinned source for unchanged anchors and keep the path to the full file diff available.
- Keep automatic PR findings inline in the Chat sidebar. Follow linked findings to their flow and source in the middle pane. The separate Flow details dialog contains the selected flow title and summary.
- Show available behavior summaries on map cards. A finding with a validated flow target also gets a clickable row on its box. Both entry points use the same finding target and retain the selected source beside the map. Findings without a target stay in Chat.
- Use the shared Storybook palette. Mark the current step and source line with a narrow gold edge on a low-contrast blue surface. Keep body text on neutral surfaces. Use blue calls and dashed red returns so direction is legible without color.
- Remove the Map options button and dialog from the review workspace. Keep ordinary flow navigation, zoom, fit, and list controls available.

- Use the active theme across the header. Code Flow returns home. Keep the source picker, bounded input and Open or Refresh together, with Sidebar, Light mode and Help aligned on the right. Center the header with the inbox and use the workspace width during review.

## Verification

Compare Window Fixture Review and Window Fixture Linked Findings with the native workspace. Record opening a linked finding, checking its selected line and surrounding source, opening Flow details, and toggling the sidebar. Verify the normal window opens maximized and the map toolbar matches the reference.

Verify a linked finding from both the map and Chat, including after resizing the sidebar. A finding row must never shift step indices or approve a box.
