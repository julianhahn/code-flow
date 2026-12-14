# 0009. Route calls and returns without obscuring the review

**Status** Accepted

**Date** 2026-12-12

## Context

Fixed offsets caused several returns to overwrite one another on the GPU map.

## Decision

Reserve space for cards and measured text before routing. Give overlapping returns separate ports, readable caption rows and rails. Keep the active path prominent and the immediate caller and continuation visible where space permits. Recompute geometry on layout changes. Preserve selection during zoom and follow the camera rules in [0001](0001-review-navigation.md). Keep directional arrows and dashed returns legible without color.

When several calls reach the same lower box with identical captions, keep each source outlet and join them above the destination with one caption and arrow. Keep different destinations, captions and edge kinds separate. Draw the selected path above inactive routes. Never change the underlying call graph to simplify the drawing.

## Verification

Use the [seven-caller fixture](../../desktop/storybook/call-lanes.fixture.json) from PR 28615. Include unequal caller heights and a caller on the destination row. At 85–100% check for one caption, one incoming line and no wire through the text.


Run the [shared return fixture](../../tests/visual/return_lanes.py) in both themes from 100% to 85%. Check distinct ports, rails and captions. Also inspect long captions, dense graphs and narrow windows. Test the same three returns with another column starting only 72 units from the target. Reserve the actual caption width plus rails and padding before drawing the next column or file cards. Unrelated columns keep their original spacing. Compare the label ink with the isolated case at every tested scale. These cases do not establish general collision freedom.
