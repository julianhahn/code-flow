# 0003. Bind Chat to the review selection at send time

**Status** Accepted

**Date** 2026-12-11

## Context

The diagram and source inspector maintain separate selections. Reading only the active diff card caused Chat to attach the PR overview even when the reviewer had selected a behavior.

## Decision

- Default to General PR chat. Include the current automatic report in display order with every question, including when a session resumes. Treat findings as claims to check against code. Never present them as verified facts.
- Offer a separate conversation for each finding in the Chat header. Include the selected finding, its available source location and coverage summary. Reconnect using the saved ACP session for the same checkout and comparison when supported. A fresh session receives up to twelve recent messages at this head, each limited to 1,200 characters. Always attach the current report or finding independently of that fallback. Isolate its saved history and ACP session by PR, revision and finding identity. Keep drafts separate when switching. Following a source link or moving through the map does not switch conversations. Check Finding Thread and Linked Findings, then return to General PR chat.
- Find and definition previews supply their visible file and line to chat when no explicit code selection overrides them.

- Capture the PR and pinned commit when the reviewer sends a message. Use highlighted diff text and its row range first. Otherwise use the visible inspector target, the selected flow box, or the active folder-map file, in that order. Include the relevant diff and source line when available. Show the attachment in Chat before sending.
- Keep that snapshot with the message. Moving to a different box or changing the comparison affects the next question.
- Show surrounding pinned source for an unchanged flow anchor, including lines outside the diff hunk when available. Highlight the anchor. Selected source outside the diff can be sent to Chat without inventing diff row numbers.
- In the Chat composer, Enter submits through the same action as Send. Shift+Enter inserts a newline. Neither shortcut changes review approval.
- Show a submitted question in the transcript immediately, before the service acknowledges it. Keep the question visible while another operation finishes. If the context changes before dispatch or the service rejects the request, show the failure and preserve the draft for retry.
- Wheel input over the transcript, including selectable messages, findings and gaps, scrolls the conversation in either direction without changing focus or moving the map or diff. Returning to the bottom resumes following. Test wheel events with focus elsewhere, including during streaming. Setting the scroll offset directly does not exercise input routing.
- Follow streamed replies while the reviewer is at the bottom. Scrolling up pauses following. Sending a question returns to the latest messages.
- Run the automatic PR review separately from reviewer questions. Its report uses the pinned PR diff and has its own saved result. Opening the report or running it in the background leaves the review selection available to manual Chat.

- Run the agent turn in the background. Keep review navigation available while it streams. Display the reported model and effort when available. Allow one turn at a time and keep Stop available. Stopping retains partial text marked incomplete and immediately permits another question once the adapter exits. A late reply belongs only to its original comparison. Restore saved messages with their original file and selected lines. Never reuse a previous highlight after navigating to another box.

- Sending, waiting, streaming and finishing a reply keep the sidebar divider and composer fixed. Reserve the scrollbar gutter once. Each message fills the remaining width after its role inset, including short replies. Check the same long conversation before and after Send and after narrowing and widening the sidebar.
- Keep questions, source ranges and reply prose within the visible Chat width when a scrollbar appears or the sidebar resizes. Wrap long source labels. Code blocks may scroll inside their own area.
- For Codex ACP, respect the configured model when offered. If the adapter advertises a nonempty model catalog that excludes the configured model, select an advertised session model at the same effort when possible before submitting. Display the effective model and effort. Keep global settings unchanged and never silently replay the question.

- Chat message bodies support text selection during streaming and after completion. The platform copy shortcut copies selected text, or the focused message body when nothing is selected. Paste from a focused message inserts plain text at the draft selection and focuses the composer without sending or approving. Keep native editing shortcuts in the composer.

## Verification

Use the [Pi fixture](../../tests/visual/commands/pi) and [service tests](../../tests/desktop_service.py) for offline inputs. Separately verify selected source attachment, unchanged context, following a streaming reply, scrolling up and returning to the latest message in the native client. Force a reply poll and a Right Arrow press in the same event loop turn. Verify navigation still changes the inspector while the sent message retains its original source.
