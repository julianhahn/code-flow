# 0010. Bound the first wait and keep the review responsive

**Status** Accepted

**Date** 2026-12-12

## Context

A 47-file review spent almost four minutes planning before the first flow worker started.

## Decision

Measure from opening a review through checkout, planning, validation and first display. Aim for a usable overview within ten seconds. Cap the blocking wait at 60 seconds. Start source analysis and planning concurrently. Independent auditing must never gate the first usable path. Give each later flow its own minute. At the limit expose available source, evidence and completed explanations, label missing coverage and allow review while remaining work continues. Distinguish an explained flow from a fallback. Preserve [0002](0002-progressive-flowgen.md) review gating.

## Verification

Report cold and warm runs separately. Record elapsed time to first paint, overview, first explained flow and fallback. Exercise slow and silent workers. Proposed regression targets are first loading feedback within one second, local filtering of 427 PRs within 100 ms per keystroke and no input stalls over 100 ms during zoom or resize. Measure on named hardware and report unmeasured targets explicitly.
