# 0001. Preserve keyboard review order and approval behavior

**Status** Accepted

**Date** 2026-12-11

## Context

The folder map is spatial. A flow review is a sequence of behaviors and remaining file changes. During UI changes, spatial navigation displaced the sequential review path and several approval shortcuts disappeared.

## Decision

Open in Zed from the inspector or definition opens a new Zed workspace rooted at the separate review checkout. Pass the absolute path and source coordinates after verifying the pinned head, clean tree and tracked file. Never reuse an unrelated project window or fall back to the main checkout.

Ctrl+click (Cmd+click on macOS) on an added or unchanged JavaScript or TypeScript identifier in the source pane uses the TypeScript language service at the pinned head. Support both graphics and text views. Keep the clicked file and UTF-16 position through background work. When the resolved head file and line are in the continuous diff, jump directly to that declaration in place. Keep the map and approvals unchanged, point the editor at the declaration and allow Escape to return. Use the Identifier Definition fixture. Otherwise open a separate definition window scrolled to the highlighted declaration, with its path and line. Use the diff syntax palette in both themes. Mark the declaration with a background tint and leave the text unselected so the system selection cannot hide syntax colors. Closing it returns to the review without changing approval. Report a miss or lookup error explicitly. Check an imported method declared below the fold with the Method Definition fixture.

Find temporarily previews matches across changed files. Double-click selects the entire code identifier, including underscores and dollar signs, and highlights its other occurrences in the continuous diff without scrolling. Ctrl+C copies the selection and Ctrl+V pastes into Find. Prefill Ctrl+F from a single-line code selection even when Find is already open. Check Identifier Selection with mouse release, copy, paste and repeat Find. Enter and Shift+Enter cycle through matches in reading order. From the flow map, scroll to the match in the same continuous diff without switching to folders or moving the map. Show the matched path and target it in the editor. Disable approval actions during the preview. Include tests regardless of folder filters. From folders, keep the folder filter and file preview. Back in the search bar and Escape restore the original flow, box and step, including an Other changes file, or the original folder selection if Find began there. Reopening Find, cycling hits and a query with no results must preserve that starting point. Restore keyboard focus to the map. A late search result cannot reopen the preview. Never restore a position from a different review. Verify both exit paths with the Diff Search Return story and the Windows offline review.

| Action | Flow review | Folder map |
| --- | --- | --- |
| Right / Left | Follow each entry box and its calls in step order, visiting a shared box once. Then visit remaining file cards by column and continue into the next flow. Left reverses that order. | Move to the adjacent populated column, preserving vertical position. |
| Down / Up | Down or J advances through steps and continues to the next review item. Up or K reverses the order and lands on the previous box's last step. | Move within the current column. |
| Ctrl + Left / Right | Switch flows directly. | |
| Space / V | Approve and advance. Undo stays in place. See [ADR 0004](0004-space-v-approval-advance.md) for the change from the original rule. | Mark the file Viewed and advance to the next unviewed file below it in the same column. Undo stays in place. |
| Enter / approval control | Approve and advance in Right Arrow order. Undo stays in place. | The Viewed checkbox follows the same rules as Space and V. |

In the folder map, preserve the visible file row within the adjacent column, clamped to its last visible row. Skip hidden specs and empty columns. Vertical movement and Viewed advancement stop at the column boundary.

Panning keeps the current selection. Text fields and focused controls keep their own Space and Enter behavior. Chat uses Enter to send and Shift+Enter for a newline under ADR 0003. Keyboard and toolbar actions share the same review order. Advance after saving the marker so a failed write leaves the reviewer on the item they tried to approve.

On entry to a box or its first step, bring the box title into view. If the box is taller than the viewport, favor the title and beginning of the box. Later steps only scroll as far as needed to show the selected row. Camera movement respects reduced-motion settings.

Open detailed flow diagrams at 85% zoom to leave room for nearby boxes. Keep the chosen scale while stepping through the review.

Use the overview plan order for the picker, first entry, review traversal and flow shortcuts, even when later diagrams finish first. Skip pending entries while navigating. Keep unplanned file groups at the end in their original relative order. On resume, a valid saved selection takes precedence over first entry. Order is independent of the stored diagram IDs used by findings, progress and preview evidence.

## Verification

The [service tests](../../tests/desktop_service.py) check item and step order. The [folder navigation fixture](../../tests/visual/navigation.py) covers folder movement. Verify real key bindings, Chat input focus and tall-box camera positioning separately in the client.
