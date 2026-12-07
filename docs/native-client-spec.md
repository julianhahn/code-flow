# Native client review specification

This is the product reference for rebuilding Code Flow on Windows, macOS, or Linux. [Storybook](../desktop/storybook/README.md) defines the visible components, tokens, full screens, and interaction states. [Shared Rust](../crates/core/src/lib.rs) defines review data and repeatable decisions, including flow validation, call order, step traversal, and diff anchors. The [desktop service](../src/canvas/native_review.rs) exposes review actions and state to native clients. Platform code handles rendering, input, and OS integration. Windows renders with WinForms, Direct3D, Direct2D, and DirectWrite. macOS uses AppKit and Linux uses GTK. Windows and macOS package the Rust host without the GTK feature. The older Linux and macOS views have open parity gaps. See the [parity checklist](native-parity.md).

## Open and resume

- Start in a maximized desktop window with the regular window controls. Use the current display’s available space and scale. The map, code, and chat regions must remain usable when the app moves between displays.
- Start with one empty search field. Show the full pull request history, newest first, on Home. Offer **Resume** for the three latest opened PRs with a saved diff. Older history entries open the PR overview. As the user types, show suggestions below the field. Never write the restored review identifier into the search field while the user is typing.
- Search PR numbers, PR titles, and branch names together. Accept a number with or without a leading hash. Show a PR’s number and title, and label branch results. Support click, arrow keys, Enter, and Escape. Debounce input and discard results from older queries.
- For title lookup, use GitHub’s repository-scoped search and allow fuzzy matching of recently returned titles. Match branch names fuzzily against known refs. Keep failed sources separate so a failed PR lookup can still show branch matches. GitHub REST covers PR search and provides metadata when GraphQL is unavailable.
- Resume opens the saved revision, diff, and available map without fetching. Persist the review position and approvals with the revision. Explicitly opening or refreshing a PR checks the remote revision and reuses the saved map when the comparison is unchanged.
- Keep the empty or opening state calm. Show one clear message and the relevant action. Mount the map, code actions, and review progress once there is a review. Check for app updates independently of opening a review.

## Overview and review workspace

- Selecting a PR from search opens its overview. Show the PR title, status, changed files, and purpose. Make **Review flow** the main action when a flow exists, and use **Generate diagrams** when it needs to be created. Offer the diff map as a secondary action. Show **Back to flow** only when a flow exists.
- Put the flow map and code side by side. Give the selected step sentence and its code the strongest emphasis. Place progress and the next action where a reviewer can see them without filling the header with controls. Keep the optional Chat, Files, Conversations, and Notes sidebar collapsed by default and use a visible icon to open it.
- Use one continuous code pane for all changes assigned to the flow. Order that list by the review steps. Clicking a step or an evidence line scrolls to the corresponding code and highlights it. Starting a flow shows its first step in context. Keep the code pane wide enough to read long lines and let the user adjust the split.
- Keep syntax colors readable on added and deleted rows. The focused line uses a light blue background in light mode and a clear equivalent in dark mode. Keep selection stable while dragging or scrolling. Save the user’s code font size. Support finding changed text and following definitions with the platform’s primary modifier and click.
- Use consistent approval controls for flow cards and evidence. Keep selection and approval visibly distinct. Evidence uses compact selection markers and supports shift ranges and modifier multi-select so translation files can be reviewed together. Show which changed lines are already covered by approved flow cards. Keep file-viewed state distinct from box approval.
- Keep map cards populated when zoomed out. Preserve step hit-testing at the same scales at which steps are drawn. Fit, pan, and zoom act on the map camera. Double-clicking a card focuses the map on that card. Keep hover feedback clear of the text being reviewed and skip step tooltips.

## Shared navigation

- Right goes to the next item in review order and Left retraces that order. Walk the first entry’s calls before moving to the next independent entry. Within a call branch, finish deeper items before returning to the next sibling. Follow with unlinked cards, then other changes in column order. At a flow boundary continue into the adjacent flow when there is one.
- Up and Down move through the steps within a box. At a box boundary, go to the trailing or leading step in the adjacent box in review order. Primary modifier plus Left or Right switches flow directly.
- Enter, Space, and V act on the review item in focus. Approving a box or marking focused evidence viewed advances to the next item. Returning to an approved item lets the reviewer undo it. Inputs, text selection, and dialogs retain their native key behavior.
- Keep the review place when GitHub changes. Offer **Refresh now** and **Later**. Show the notice once for the detected revision. Refresh updates the pinned review on request.

## Review chat and generated explanations

- Use one open-ended composer. Send the selected code, pinned revision, current flow and step, and the relevant map explanations. Let people ask questions and ask for edits in the same conversation. An edit offers a diff preview and an explicit push action. Verify the pinned revision before preparing or pushing an edit.
- Give review chat its own session. Reuse that session across restarts and let the reviewer start a new one. Keep map generation separate. Render code blocks, lists, and tables in replies. Scroll to the start of the new reply so the reviewer can read it in order.
- Use plain English for readers who speak English as a second language. Use the project’s own vocabulary. In Plancraft, use **position** for a priced document line. Start with what the user sees or what the code does. Keep sentences short and put detailed conditions in the steps where they matter.

## Prove parity before shipping

1. Reuse Storybook’s labels, tokens, and fixtures. Add or update the reference story when the experience changes. Build new native clients against the shared behavior above and fill gaps in the reference as they are found.
2. Compare full windows and changed interaction states at the same size, theme, data, and sidebar state. Include a normal 1080p window and a 4K render. Inspect the images in addition to checking automated comparison results.
3. Record the displayed native window with real input for each changed feature. Check that the input moved the intended control. For motion, inspect sequential frames in both directions. During divider drags, the map, code, and their toolbars must move together. Offscreen captures and isolated renderer timings supplement this check.
4. Exercise each client’s actual entry points for the changed behavior. Run the shared Rust and packaging checks on the supported platforms. Report which clients and screens were verified. A passing package build alone does not establish UI parity.
5. After installing, close the running instance gracefully, start the updated app via its usual shortcut, and verify that the window appears.


The PR overview offers **Review with agent**. It opens Chat and fills an editable draft for the pinned PR. The user sends the draft. The review follows the PR description and covers the full diff, including changes outside the map. Findings include evidence, impact, and a suggested fix or decision.

For this draft, Code Flow uses the ACP adapter's recommended model when available and the last effort level in the adapter's ordered list for that model. If the adapter supplies no recommendation, it keeps the active model. Set `CODE_FLOW_REVIEW_MODEL` or `CODE_FLOW_REVIEW_EFFORT` in the desktop launcher's environment to override these choices with adapter option IDs.
