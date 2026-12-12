# 0007. Explain the PR before the reviewer enters a flow

**Status** Accepted

**Date** 2026-12-11

## Decision

- The PR overview leads with what changed for the people affected. Use everyday language and a concrete example when supported by the evidence. Keep implementation details and edge cases available in the diagrams. Avoid example-specific prompt rules that steer future reviews toward a predetermined result.
- Show the whole PR visually, with a short introduction to the flows available through **Review by flow**. Explain each flow’s role in the larger change. Order the flows by the user or system journey where the evidence supports an order.
- In the detailed workspace, show the selected flow’s short explanation near its picker. Provide enough pinned source around the selected statement to understand it, including statements outside a changed hunk.
- During FlowGen, show the current phase, actual model and effort when available, elapsed time, and useful activity such as progress to the next flow. Keep the usable PR view available. Open the first ready flow directly and prepare the later ones in order in the background. Preserve prior usable output when a worker hits its limit.
- Start automatic PR review and show its findings only after all flows are ready. Keep findings inline in Chat as described in [ADR 0008](0008-review-workspace-layout.md). Each linked finding selects its box or source step, including in another flow.
- Keep the sidebar closed by default. When opened, its tabs and content share one pane on the overview and in the workspace. Resizing and reopening preserve the conversation and the selected source. For applicable flows, preview evidence can use a configured preview account, flags, locale, and test data with user control over sign-in.

[Flow overview and workspace fixtures](../review-design-reference.md#pr-overview-and-generation)

## Review goals

Group related paths under collapsible user or system goals on the PR overview. Keep every independently triggered flow selectable in its original plan order. A shared file or data field alone does not establish a common goal. Use flat presentation for small or ungrouped plans and older caches. Show planned and ready counts separately. Changed-line counts do not determine the number of journeys. Validate coverage and contiguous membership before publishing the plan. The detailed flow remains the unit of generation, navigation and review under ADR 0002.
