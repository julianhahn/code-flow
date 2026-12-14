# 0013. Make reproduced failures permanent regression cases

**Status** Accepted

**Date** 2026-12-12

## Context

Whole-window drift passed while small but important regions were unreadable.

## Decision

Follow [0005](0005-native-design-parity.md). Save a minimized shared case before implementation. Define the expected state and the observable failure. Run the prior build, change the implementation, then replay identical input on the candidate. Keep the failing and passing artifacts separate. Review before, during and after frames alongside the complete page. Fix and rerun until the case passes. Reconcile the component, behavior ADR and verification links. Keep missing or skipped cases visible as unverified.

## Verification

Exercise the [screen inventory](../review-design-reference.md) from inbox through findings. Include interrupted generation, timeout, selection preservation, long lists, approval and undo, Chat context, sidebar transitions and dense routes. Record build, fixture, platform, DPI, viewport, theme, zoom, timings and failures. A fixture replay cannot establish live service latency. See the [Windows harness](../../tests/visual/windows_full_window.py).

For recovery and findings, also replay a completed comparison when available using the [saved Windows review check](../../tests/visual/README.md#saved-windows-review-replay). Keep the repeatable fixture independent of private data. Check both the saved finding target and what is legible after the jump.

### Regression coverage for the review workspace

Run [windows_source.py](../../tests/visual/windows_source.py) for identifier selection and definition jumps. In a disposable clipboard environment set `CODE_FLOW_TEST_CLIPBOARD=1` and check for the identifier-paste capture. A skipped clipboard check is not a pass. Run [windows_chat.py](../../tests/visual/windows_chat.py) for Find and return, and [windows_progressive.py](../../tests/visual/windows_progressive.py) for refresh, stack status and finding thread switches. Pair those captures with [desktop_jobs.py](../../tests/desktop_jobs.py) to check the actual report context, separate saved transcripts and approval-to-merge transitions.

For every changed action, cover each supported input route and its observable outcome. Exercise the original controls, including mouse release and keyboard handling. Calling a command handler directly cannot verify the input path. Include a negative case, repeat activation, and a pending background request where applicable. Keep adjacent actions in the same regression suite.
