# 0008. Keep the selected source beside the flow map

**Status** Accepted

**Date** 2026-12-11

## Decision

- Open the Windows review app maximized in a normal desktop window.
- Put the selected step and changed-line preview in the middle pane beside the flow map. The continuous diff contains every changed file and hunk once, including tests and changes outside the selected flow. Label it All changes. Keep the map, step navigation and approval scope tied to the selected flow. Show surrounding pinned source for unchanged anchors and keep the path to the full file diff available. If a selected line is outside the displayed hunks, show a labeled excerpt at the pinned base or head revision. Highlight the exact numbered line. Never highlight the file heading as a substitute. Report unavailable source explicitly. Check Source Outside Diff and navigate to a changed line and back.
- Keep automatic PR findings inline in the Chat sidebar. Follow linked findings to their flow and source in the middle pane. The separate Flow details dialog contains the selected flow title and summary.
- Show available behavior summaries on map cards. A finding with a validated flow target also gets a clickable row on its box. Both entry points use the same finding target and retain the selected source beside the map. Findings without a target stay in Chat.
- Use the shared Storybook palette. Mark the current step and source line with a narrow gold edge on a low-contrast blue surface. Keep body text on neutral surfaces. Use blue calls and dashed red returns so direction is legible without color.
- Remove the Map options button and dialog from the review workspace. Keep ordinary flow navigation, zoom, fit, and list controls available.

- Use the active theme across the header. Code Flow returns home. Keep the source picker, bounded input and Open or Refresh together, with Sidebar, Light mode and Help aligned on the right. Center the header with the inbox and use the workspace width during review.

In Chat, wrap the complete finding title at the available width. Keep the entire linked title keyboard accessible. Explain recognized priority prefixes in plain language (P0 critical, P1 high, P2 medium, P3 low). Keep the original marker beside the label. Never infer a missing priority. Keep unmapped findings readable without a jump action. Selecting a finding brings its priority, title and explanation into view together where space permits. Mark the current target until navigation leaves it. Keep the composer visible as the pane narrows. Scroll findings vertically, with no horizontal scrolling to read the report. Keep the model status and attached context readable. Verify narrow and widened panes in both themes, including a 1280 by 760 laptop window.

## Verification

Compare Window Fixture Review and Window Fixture Linked Findings with the native workspace. Record opening a linked finding, checking its selected line and surrounding source, opening Flow details, and toggling the sidebar. Verify the normal window opens maximized and the map toolbar matches the reference.

Verify a linked finding from both the map and Chat, including after resizing the sidebar. A finding row must never shift step indices or approve a box.
