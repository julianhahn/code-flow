# 0005. Build each native client from the same review references

**Status** Accepted

**Date** 2026-12-11

## Decision

- Before native implementation, update Storybook for any UI change and check the affected screens, components, and states. Record changed decisions in the ADRs and reconcile conflicting guidance first.

- Storybook is the reference for page structure, component states, visual hierarchy, labels, and responsive layout. Its stories use shared, offline fixtures. Native clients implement those designs with platform controls and platform typography, focus, accessibility, and window conventions.
- The ADRs define workflow behavior and interaction order. Put pure review rules in the shared Rust core where clients can reuse them. Keep operating-system integrations in platform adapters.
- Review Home, the PR overview, the workspace, and the sidebar as complete screens. Include light and dark themes, closed and open sidebar, and narrow and wide layouts. A component screenshot alone cannot establish page parity.
- Verify a native build using the same fixture, selection, viewport, theme, and sidebar state as the corresponding Storybook reference. Record the platform and the build checked for each state. A platform with missing fixtures or captures stays explicitly unverified.
- Treat transitions as test cases. Capture displayed frames before, during, and after the triggering input. For paint regressions, prove the fixture exposes the prior failure and assert on the first presented frames, as well as the settled layout.
- Use the existing GPU renderer on Windows. Keep selected content visible while panning and zooming. Keep detailed text visible on sparse maps. In dense maps, fade secondary text only when zoomed far out.

[Screen and transition inventory](../review-design-reference.md)
