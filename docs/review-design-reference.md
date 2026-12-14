# Code Flow review design reference

## Version lineage

| Version | What to take from it |
| --- | --- |
| Local GTK source backup `0d0e4ed` | Behavior reference for the personalized inbox, progressive FlowGen, review links, source context, and keyboard route. |
| GitHub `main` at `67597ae` and [Windows GPU PR #26](https://github.com/julianhahn/code-flow/pull/26) | Native package and GPU canvas foundation. |
| Local `codex/reconcile-local-review` | Integration working copy. Contains the GPU ports and sidebar fixes. Treat its captures as evidence of current behavior, including defects. |
| Draft [PR #30](https://github.com/julianhahn/code-flow/pull/30) and [PR #31](https://github.com/julianhahn/code-flow/pull/31) | Shared-core extraction and AppKit layout work. Check which behaviors landed before reusing them. |

Use the [ADRs](adr/README.md) for workflow behavior and the [Storybook inventory](../desktop/storybook/Review.stories.js) for presentation. Keep the native toolkit in charge of fonts, focus, accessibility, and the window. Reconcile conflicting screenshots by tracing them back to the user decision, then update the reference before implementing a screen.

## Home and discovery

| Screen or state | Reference | Native verification |
| --- | --- | --- |
| Open a PR | Window Fixture Inbox Open Actions | Exercise title click, body double-click and Enter. Ignore the stack header. While polling, open the originally selected PR once, even if rows move. |
| Approval and merge lifecycle | Window Fixture Stack Refreshing, Stack Updated and Dark Stack | Keep cached cards during refresh. Check the last successful update, viewer approval, a newer head and a merged sibling. Refresh with no personal search hits and remove the stack only on full merge. See [0006](adr/0006-personal-review-inbox.md). |
| Personal inbox with stacks, dates, and background summaries | Window Fixture Review Inbox With Stacks and Window Fixture Alex Oldest First | Start signed in, search for an author, sort oldest-first, and keep the stack in base-to-tip order without another fetch. |
| Incomplete background summary | Window Fixture Personal Pull Requests Summarizing | Open and search the list before summaries arrive. |
| Empty search and signed out | Window Fixture Personal Pull Requests No Matches and Sign In | Clear the query, sign in through the configured CLI, and refresh. |
| Repository author results | Window Fixture Author Pull Requests | Find an unassigned PR from a named author. Return to the personal inbox. |
| Branch picker, recent review, and resume | Window Fixture Branch Picker and Window Fixture Dashboard | Open a branch or PR, then resume the selected comparison. |

## PR overview and generation

| Screen or state | Reference | Native verification |
| --- | --- | --- |
| Overview with a plain-language outcome, whole-PR visual, and introduction to the flows | Window Fixture Review Plan and Review Plan Dark | Compare a cold open and a cached reopen. Each flow explains its part in the overall behavior. |
| Long PR overview | Window Long Review Plan and Window Long Review Plan Dark | Check the primary action before scrolling, expand the path counts, and open each ready diagram from the saved plan. |
| FlowGen running and first flow ready | Window Fixture Generating and Window Fixture First Flow Ready | Hold the second worker, inspect the first flow, and check model, effort, phase, and elapsed time. |
| First minute expires | Window Fixture Source Fallback | Run `tests/desktop_jobs.py <binary> --slow-plan` with Python. Confirm the diff and source trace are available while planning continues. |
| Interrupted generation | Window Fixture Resuming Flows | Relaunch during a held second flow. Check the first flow survives, the second resumes and findings wait. Repeat after an explicit stop and verify it stays paused. |
| Generation stopped or timed out | Window Fixture Flow Generation Paused | Confirm progress ends, ready flows remain usable, and the review agent does not start on an incomplete set. |
| Out-of-order completion | Window Fixture Recovered Order and Recovered Order Previous | Restore the second diagram when it was saved first. Navigate back to the first, then forward. Check the picker, source, step and flow numbers. |
| Streaming Chat | Window Fixture Streaming Chat and Chat Scrolled Up | Hold a reply open, navigate, check the pinned question, scroll up, resume following, then reopen history. |
| Single file approval | Window Fixture Evidence First and Evidence Advanced | Press Space or V to move down the first column. Undo retains the current card and source. |
| Long finding titles | Window Fixture Long Finding and Long Finding Dark | Resize the sidebar. Check the explanation above the map wraps through the final sentence about unverified calls. Verify the complete title wraps, its priority is readable and the jump still works. |
| Restored findings | Window Fixture Restored Findings | Close and reopen the saved comparison, follow a saved finding and verify the source and card. Confirm no new automatic review ran. |
| General chat and finding threads | Window Fixture Linked Findings and Finding Thread | Ask about a finding before clicking it. Switch threads, follow the finding to code and return. Verify separate drafts, history, ACP session and report evidence with [0003](adr/0003-chat-review-context.md). |
| Automatic findings | Window Fixture Linked Findings | Wait for the final flow and click a finding that lands in a different flow at the selected source line. Keep an unlinked finding readable. |

## Workspace and sidebar

| Screen or state | Reference | Native verification |
| --- | --- | --- |
| PR-wide diff and selection | Window Fixture Identifier Selection and Diff Search Return | Double-click a name, release the mouse, check other occurrences, copy, open Find, clear and paste. Cycle hits outside the active flow, then return to the original step. Check [0001](adr/0001-review-navigation.md). |
| Definition inside and outside the diff | Window Fixture Identifier Definition and Method Definition | Ctrl+click a call. Verify the language service target file, line and editor column. Escape restores the call site. Check the highlighted popup when the definition is outside the continuous diff. |
| Flow map, selected code, and remaining files | Window Fixture Review, Window Fixture Folders, and Window Fixture Evidence | Walk entry boxes and steps in review order, then visit the first remaining file and continue through the rest. Reverse the route. Space, V, and Enter follow the ADR. |
| Sparse and dense zoom, pan, and selected code | Selected Map Card, Zoomed Out Map, and Window Fixture Middle Drag | Capture pointer-anchored zoom and panning. Check text stays visible on sparse maps and the selected step remains inspectable. |
| Chat, Files, Conversations, and Notes | Window Fixture Sidebar, Files, Conversations, and Notes | Toggle Chat from the overview and folder map with populated history. Reopen, drag the divider in dark mode, and capture the first visible frames. Verify tabs and content share the same pane. |
| Diff search, definitions, code options, revision notice, edit preview, and shortcuts | Window Fixture Diff Search, Definition, Code Options, Refresh, Edit, and Shortcuts | Exercise the normal entry point and return to the same selection. |
| Preview setup and captured evidence | Window Fixture Flow Preview Setup and Flow Preview Evidence | Show only for applicable flows. Verify the configured session, flag, locale, and test data with the preview fixture. Use fixture credentials and test data. |

## Comparison protocol

For each screenshot pair, record the client, commit, story ID, fixture PR and revision, selected file or step, viewport, DPI, theme, zoom, and sidebar state. Keep the approved reference separate from the actual capture. If the story and native capture use different data, regenerate one side before judging parity.

| Transition | What fails the visual check |
| --- | --- |
| Open, close, and reopen populated Chat from the folder map | Detached tabs, duplicated toolbar controls, half-painted widgets, blank previously loaded history, or a stale pane following the splitter. |
| Resize a populated dark sidebar, then return from overview to review | A tab outside its pane, a gap between the tabs and content, or a map or diff that fails to repaint as it becomes visible. |
| Type and sort with “alex” in the inbox | Unmatched authors suddenly appear, stack order changes internally, or typing performs a network fetch. |
| Hold the second flow and open the first | The first flow is blocked, the status hides the active phase, or automatic findings appear before completion. |
| Click a finding linked to another flow | The wrong flow, box, file, or source step becomes active. |
| Zoom a sparse map and then a dense map | Sparse labels disappear or the selected box loses its details. |

For the inbox, use the shared author fixture in Storybook and the Windows harness. The fixture has a standalone PR followed by a two-PR stack. Assert that the first stack row reserves space for its heading, the connected rows stay in order, and the result column stays bounded. Review the paired inbox capture at the matched viewport.

Capture the displayed window around timestamped input and inspect intermediate frames, especially the first frame after a toggle. Run the same case on a known broken build before claiming a regression is covered. Use [the desktop service fixture](../tests/desktop_jobs.py) for the generation and findings sequence, [the Windows workflow capture](../tests/visual/windows_progressive.py) for the native surface, and [the window capture harness](../tests/visual/windows_full_window.py) for the sidebar. Storybook documents what should be seen. Presented frames verify what was drawn.

## Builder handoff

1. Reconcile the reference first. Review each full-window story and link any missing state to the corresponding ADR. Record pending designs explicitly.
2. Build the first slice on the Windows GPU client from the accepted references. Start with Home, the overview, and the path through the first flow and a linked finding. Keep the shared behavior and source identity intact.
3. For each slice, compare a Storybook capture with the matching native capture before and after the change. Use fixture data, viewport, theme, tab, and selection consistently. Check wide and narrow layouts and both themes.
4. Run scripted transitions with real presented-frame capture. Include folder map with populated Chat, repeated toggle, and a wide drag. A regression test should catch the prior broken state. Inspect flagged transition frames before accepting the build.
5. Apply the same reference to AppKit and GTK. Record completed surfaces and verified transitions per platform. Preserve the backed-up GTK version and keep the active GPU app identifiable.
