# 0004. Advance after approving with Space or V

**Status** Accepted

**Date** 2026-12-11

## Context

[ADR 0001](0001-review-navigation.md) originally kept selection in place after a Space or V approval in flow review. That required a separate navigation action for each box.

## Decision

Space and V approve the current item and advance in Right Arrow order once the marker is saved. Pressing either key on an already approved item undoes approval and keeps the selection there. At the end of the review, approval stays on the last item. Folder-map advancement and normal input handling follow ADR 0001.

This includes the remaining file cards inside a diagram. Approving a single card advances from that card, down its column before moving to the next column or diagram. When entering a file card, highlight its first remaining changed line on the correct side of the diff. Fall back to the file heading if it has no source coordinates. Approving multiple selected cards together preserves the current position. Undo on the current box preserves its exact step and source line. At the final stop, keep the current step in view.

## Verification

The [service fixture](../../tests/desktop_service.py) checks approval and undo. Exercise Space and V separately in the native client, including the final item and focused text fields.
