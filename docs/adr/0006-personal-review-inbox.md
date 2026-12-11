# 0006. Keep the review inbox responsive and searchable

**Status** Accepted

**Date** 2026-12-11

## Decision

- Discover the GitHub identity from the existing authenticated CLI. If credentials are unavailable, show how to sign in and retry from Home.
- Fetch the personalized list once at startup and refresh it on demand. Search and sorting use the loaded results. The list includes authored, assigned, and review-requested PRs.
- Search title, branch, author, description, and PR number. Filter out irrelevant rows before sorting. Start a new search or sort at the first result. An author prefix such as “alex” should constrain the results when it matches a known author in the list. “Oldest first” then sorts those results.
- Offer a separate GitHub author search for PRs outside the personalized inbox, including requests made in Slack or verbally. Keep the current search scope visible.
- Show creation date and the actual date the viewer was requested to review, when present. Keep each stack together in base-to-tip order and show the positions even if search hides some members.
- Use PR title and summary as the main reading order. Place author and branch below them, show labeled dates alongside, and connect numbered stack entries visibly.
- Give each stack a one-sentence AI goal above its first visible PR. Explain the shared outcome using the ordered titles and descriptions from the fetched scope before local filtering. Label partial coverage when GitHub reports more members. Omit unsupported goals. Generate in the background and reuse cached goals until membership, order or content changes.
- Render the list immediately. Add one or two plain-language sentences from each meaningful PR description in the background. Cache them by description content.

- From the first visible frame, skip the empty map and show a compact heading, aligned filters and a visible loading area. Show the first available GitHub search results while remaining pages and stack details load. Label partial results, keep search local and retain the query when the full list arrives. Keep the existing results during refresh.
- Keep the author lookup compact. Only show the return to personal results in author scope.

- In dark mode keep the stack on the page background. Use a short gold rule for the goal section, warm white for titles, and solid blue numbered circles on a single centered rail. Align each number with its PR title.

- When opening a review fails, keep the inbox and show the full error in a readable dialog. Check the separate clone before launching GitHub CLI in it.

## Regression check

Scroll to the end of a long inbox, narrow the list from 427 to 70 results with `sdf`, type through zero matches, then clear the query. Verify the grid stays readable, the count tracks the visible results and the selected row still opens the displayed PR.

[Home fixture and transitions](../review-design-reference.md#home-and-discovery)
