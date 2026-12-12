# 0011. Resume interrupted reviews on their pinned comparison

**Status** Accepted

**Date** 2026-12-12

## Context

Closing a review after several completed diagrams must not discard that work.

## Decision

Keep overview, diagrams and findings separately keyed to the exact comparison and compatible format. Publish validated checkpoints atomically. Restore completed paths before starting missing work. Resume an interrupted job automatically when reopening its review. Respect deliberate cancellation. Preserve selected path, box, step, camera and approvals where their identities remain valid. Keep stable targets when more paths arrive. Reject incompatible or mismatched data and explain recovery failures. Never check out a review in the protected source tree.

A retry can fill an earlier slot after later diagrams have been reviewed. Restore its original place in [navigation](0001-review-navigation.md) without renumbering stored diagrams or moving a valid selection. Test a reversed completion order, including a jump to a finding and backward and forward navigation.

Reopening a complete comparison restores its matching saved review in Chat and on the map without starting another review. Verify cached targets against the exact saved graph and preserve unmapped findings as text. Never attach a previous report to an imported or incomplete graph. A cache read failure must leave source review usable.

## Verification

Interrupt while a later worker is blocked. Relaunch and check the first diagram, position, approvals and worker invocation counts. Repeat after cancellation, with a different head and with an incomplete checkpoint. Ensure a second session cannot overwrite a completed bundle.
