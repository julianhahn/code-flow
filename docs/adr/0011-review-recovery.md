# 0011. Resume interrupted reviews on their pinned comparison

**Status** Accepted

**Date** 2026-12-12

## Context

Closing a review after several completed diagrams must not discard that work.

## Decision

Keep overview, diagrams and findings separately keyed to the exact comparison and compatible format. Publish validated checkpoints atomically. Restore completed paths before starting missing work. Resume an interrupted job automatically when reopening its review. Respect deliberate cancellation. Preserve selected path, box, step, camera and approvals where their identities remain valid. Keep stable targets when more paths arrive. Reject incompatible or mismatched data and explain recovery failures. Never check out a review in the protected source tree.

## Verification

Interrupt while a later worker is blocked. Relaunch and check the first diagram, position, approvals and worker invocation counts. Repeat after cancellation, with a different head and with an incomplete checkpoint. Ensure a second session cannot overwrite a completed bundle.
