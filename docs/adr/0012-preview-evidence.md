# 0012. Capture preview evidence with a controlled test session

**Status** Accepted

**Date** 2026-12-12

## Context

Reproducing UI behavior can require a particular account, region, flag and test record.

## Decision

For applicable UI paths, identify the preview route and prerequisites from evidence. Explain unknowns. Let the reviewer control sign-in and reuse the configured test browser session. Keep credentials out of prompts, logs, screenshots and review bundles. Use preview test data. Report missing prerequisites instead of presenting the wrong screen as evidence. Associate captures with their review revision and path. Keep code review available when preview setup fails.

## Verification

Use the [preview fixture](../../tests/desktop_jobs.py) and the Storybook setup and evidence states. Also check expired sessions, missing flags, mismatched locale and a backend-only change. Record which cases were exercised. Credential storage and automatic changes to account settings require separate decisions.
