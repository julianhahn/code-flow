# 0009. Route calls and returns without obscuring the review

**Status** Accepted

**Date** 2026-12-12

## Context

Fixed offsets caused several returns to overwrite one another on the GPU map.

## Decision

Reserve space for cards and measured text before routing. Give overlapping returns separate ports, readable caption rows and rails. Keep the active path prominent and the immediate caller and continuation visible where space permits. Recompute geometry on layout changes. Preserve selection during zoom and follow the camera rules in [0001](0001-review-navigation.md). Keep directional arrows and dashed returns legible without color.

## Verification

Run the [shared return fixture](../../tests/visual/return_lanes.py) in both themes from 100% to 85%. Check distinct ports, rails and captions. Also inspect long captions, dense graphs and narrow windows. Three returns alone cannot establish general collision freedom.
