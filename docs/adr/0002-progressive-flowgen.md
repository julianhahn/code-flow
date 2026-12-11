# 0002. Generate explained flows one fix scope at a time

**Status** Accepted

**Date** 2026-12-11

## Context

Authoring a whole PR as one FlowGen job caused long blocking waits. Relying on the deterministic trace alone opened faster but lost the plain-language explanations reviewers needed.

## Decision

- Keep the PR overview generation and cache independent of the detailed diagrams. The overview explains the user-visible result and previews the review flows.
- Treat each flow as one fix scope. Start from the pinned comparison and collect changed hunks, traceable calls and conditions, available TypeScript definitions and references, and candidate RPC or event matches. A matching name is a lead. Draw a handoff only when the evidence supports it.
- Give each scope an isolated Pi session with a UTC start time and a deadline one minute later. The first worker also respects the remaining one-minute preparation budget of the review. Ask for short, plain-language explanations of the action, deciding condition, and outcome. Keep exact source evidence on the diagram.
- **Review by flow** prepares the first diagram automatically. Generate later scopes one at a time in the background. Save each usable result for its pinned comparison as soon as it is ready.
- If a deadline interrupts authoring, keep the deterministic trace and any completed explanations. Leave unresolved edges visible as gaps. A timeout is a reason to show what is available, while preserving the explanations that already finished.
- Start automatic PR review only once every flow in the pinned comparison has a usable finished diagram. Keep the review pending if generation stops with unfinished flows. Give the review agent the diff and the completed diagram locations. A linked finding opens its flow and selects the referenced box or source step. Keep findings with no diagram location as text.

## Verification

The [home and flow fixture](../../tests/visual/home.py) verifies the first explained flow opens while the second worker is still running. The [authoring tests](../../src/backend/authored.rs) cover retaining complete explanations when a response is truncated. When investigating latency, distinguish end-to-end wait from checkout, evidence collection, model time, and validation.
