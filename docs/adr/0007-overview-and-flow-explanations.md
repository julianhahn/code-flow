# 0007. Explain the PR before the reviewer enters a flow

**Status** Accepted

**Date** 2026-12-11

## Decision

- The PR overview leads with what changed for the people affected. Use everyday language and a concrete example when supported by the evidence. Keep implementation details and edge cases available in the diagrams. Avoid example-specific prompt rules that steer future reviews toward a predetermined result.
- Before the review choices, show a compact FlowGen journey from trigger through meaningful decisions or writes to outcomes. Give shared data contracts priority. Show a verified declaration location beside the name when available. Name a changed type or field, its meaning, defaults and compatibility when evidenced. Trace producers, transformations and consumers with pinned file, revision side and line for each stop. Keep independent branches separate, never infer an edge from a shared name alone, and disclose gaps. Omit unsupported claims. A behavior-only change may show an action path without inventing a schema change. Use the same cached overview pass and leave both review choices available while it runs.
- Verify Long Review Plan in both themes and test an added type and its use beyond the first diff excerpt. Reject invalid locations without dropping the plain-language overview.
- Show the whole PR visually, with a short introduction to the flows available through **Review by flow**. Explain each flow’s role in the larger change. Order the flows by the user or system journey where the evidence supports an order.
- In the detailed workspace, show the selected flow’s short explanation near its picker. Wrap it to the available width on resize, including any caveat about unverified connections. Keep a single short line compact. Allow scrolling inside an unusually long explanation after four lines so it leaves room for the map and source. Provide enough pinned source around the selected statement to understand it, including statements outside a changed hunk.
- During FlowGen, show the current phase, actual model and effort when available, elapsed time, and useful activity such as progress to the next flow. Keep the usable PR view available. Open the first ready flow directly and prepare the later ones in order in the background. Preserve prior usable output when a worker hits its limit.
- Start automatic PR review and show its findings only after all flows are ready. Keep findings inline in Chat as described in [ADR 0008](0008-review-workspace-layout.md). Each linked finding selects its box or source step, including in another flow.
- Keep the sidebar closed by default. When opened, its tabs and content share one pane on the overview and in the workspace. Resizing and reopening preserve the conversation and the selected source. For applicable flows, preview evidence can use a configured preview account, flags, locale, and test data with user control over sign-in.

[Flow overview and workspace fixtures](../review-design-reference.md#pr-overview-and-generation)

## Long overviews

Place **Review by flow** immediately after the outcome, visible before scrolling on a normal laptop. Pair each example with its result. Follow with the plan, then labelled who, where and how, supporting facts and repository metadata. Keep long text available and wrapped. A ready diagram title opens its first box directly. Path count disclosures are independent and never change selection. Pending diagrams remain readable without offering a dead link. The main action resumes a selected box when possible.

Check the long overview in both themes and replay a completed comparison. Verify every ready title reaches its own source, including after a worker retry.

## Review goals

Generate one diagram per review goal. Expand a goal to see the paths inside that diagram. The picker, progress count, worker queue and automatic review all use the same diagrams. Keep separate triggers, branches and outcomes visible inside each map, including disconnected entry points. Never infer a call from a shared goal. Aim for one to six goals. A larger plan needs an explicit explanation of why the outcomes cannot be reviewed together. Never drop paths to meet the target.

The [review fixture](../../desktop/storybook/review-goals.fixture.json) covers 22 paths in six diagrams. Check the actual diagram count as well as the overview. Replan older oversized checkpoints under the new format and retain their files for recovery.
