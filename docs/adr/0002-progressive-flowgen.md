# 0002. Generate explained flows one fix scope at a time

**Status** Accepted

**Date** 2026-12-11

## Context

Authoring a whole PR as one FlowGen job caused long blocking waits. Relying on the deterministic trace alone opened faster but lost the plain-language explanations reviewers needed.

## Decision

- Keep the PR overview generation and cache independent of the detailed diagrams. The overview explains the user-visible result and previews the review flows.
- Treat each flow as one review goal under [0007](0007-overview-and-flow-explanations.md). Related triggers and variants share a worker and a diagram. Start from the pinned comparison and collect changed hunks, traceable calls and conditions, available TypeScript definitions and references, and candidate RPC or event matches. A matching name is a lead. Draw a handoff only when the evidence supports it.
- Use read-only Codex ACP for FlowGen planning, diagrams, supporting file explanations, the PR overview and automatic review by default. Keep these sessions independent of Chat. An explicit Pi flow model or effort continues to use Pi for diagram generation. Set `CODE_FLOW_ENGINE=pi` for the legacy pipeline. Reuse validated diagrams across engines for the same pinned comparison and retry only unfinished work. Never start a second engine automatically after a timeout.
- For a scoped regression test with no traced production changes, explain what the test sets up, calls and checks. Supply pinned statement occurrences. Do not imply that the implementation changed or the test ran.
- Give each scope an isolated session with a UTC start time and a deadline one minute later. The first worker also respects the remaining one-minute preparation budget of the review. Ask for short, plain-language explanations of the action, deciding condition, and outcome. Keep exact source evidence on the diagram.
- **Review by flow** prepares the first diagram automatically. Generate later scopes one at a time in the background. Save each usable result for its pinned comparison as soon as it is ready.
- If a deadline interrupts authoring, keep the deterministic trace and any completed explanations. Leave unresolved edges visible as gaps. A timeout is a reason to show what is available, while preserving the explanations that already finished.
- Start automatic PR review only once every flow in the pinned comparison has a usable finished diagram. Keep the review pending if generation stops with unfinished flows. Give the review agent the diff and the completed diagram locations. A linked finding opens its flow and selects the referenced box or source step. Keep findings with no diagram location as text.

## Verification

The [desktop job fixture](../../tests/desktop_jobs.py) checks progressive publication and review gating. Measure the first wait under [0010](0010-performance-budgets.md) and test restart under [0011](0011-review-recovery.md).
