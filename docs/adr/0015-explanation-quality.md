# 0015. Explain observable outcomes with source evidence

**Status** Accepted

**Date** 2026-12-12

## Context

A list of calls or a paraphrased diff leaves the reviewer to infer who is affected.

## Decision

Lead with a simple sentence naming who experiences what change and when. Give a short example when supported by the evidence. Explain the decision and outcome at each step. Preserve conditions, flag dependencies, exceptions and source locations. Distinguish observed behavior from uncertain links. Never infer RPC edges from names alone. Keep prompts independent of individual PRs and apply [0007](0007-overview-and-flow-explanations.md) for grouping.

## Verification

Compare the same pinned inputs before and after a prompt change. Include a small change, a multi-goal review and an unresolved handoff. Verify every independently triggered path remains reachable and every factual example has evidence. Record exact prompt changes, model, effort and timing. Separate actual model output from manually written fixture text.
