# 0003. Bind Chat to the review selection at send time

**Status** Accepted

**Date** 2026-12-11

## Context

The diagram and source inspector maintain separate selections. Reading only the active diff card caused Chat to attach the PR overview even when the reviewer had selected a behavior.

## Decision

- Capture the PR and pinned commit when the reviewer sends a message. Use highlighted diff text and its row range first. Otherwise use the visible inspector target, the selected flow box, or the active folder-map file, in that order. Include the relevant diff and source line when available. Show the attachment in Chat before sending.
- Keep that snapshot with the message. Moving to a different box or changing the comparison affects the next question.
- Show surrounding pinned source for an unchanged flow anchor, including lines outside the diff hunk when available. Highlight the anchor. Selected source outside the diff can be sent to Chat without inventing diff row numbers.
- Follow streamed replies while the reviewer is at the bottom. Scrolling up pauses following. Sending a question returns to the latest messages.
- Run the automatic PR review separately from reviewer questions. Its report uses the pinned PR diff and has its own saved result. Opening the report or running it in the background leaves the review selection available to manual Chat.

## Verification

The [home and flow fixture](../../tests/visual/home.py) selects diff text from the inspector, sends a question, and checks that the end of the streamed reply comes into view. The [Pi fixture](../../tests/visual/commands/pi) checks that the outgoing request contains the selected source file, line, and text.

The [source context fixture](../../tests/visual/source_context.py) exercises the wider pinned excerpt and the switch back to the full diff.
