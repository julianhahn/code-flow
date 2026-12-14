# Architecture decision records

| Record | Decision |
| --- | --- |
| [0001](0001-review-navigation.md) | Preserve review navigation and approval shortcuts across UI rewrites. |
| [0002](0002-progressive-flowgen.md) | Prepare source-linked flows one at a time, with a bounded first wait. |
| [0003](0003-chat-review-context.md) | Keep general and per-finding chats separate, attach report and source context, and stream replies. |
| [0004](0004-space-v-approval-advance.md) | Advance through the review when Space or V approves an item. |
| [0005](0005-native-design-parity.md) | Use Storybook for visuals and shared rules for native-client behavior. |
| [0006](0006-personal-review-inbox.md) | Refresh the inbox, track reviews and stack merges, and search and sort locally. |
| [0007](0007-overview-and-flow-explanations.md) | Explain the whole PR and each flow before the reviewer reads code. |
| [0008](0008-review-workspace-layout.md) | Keep the selected source beside the flow map and findings in Chat. |
| [0009](0009-flow-layout.md) | Route calls and returns without obscuring the review. |
| [0010](0010-performance-budgets.md) | Bound the first wait and keep the review responsive. |
| [0011](0011-review-recovery.md) | Resume interrupted reviews on their pinned comparison. |
| [0012](0012-preview-evidence.md) | Capture preview evidence with a controlled test session. |
| [0013](0013-verification-loop.md) | Make reproduced failures permanent regression cases. |
| [0014](0014-design-language.md) | Use a restrained geometric design and clear focus. |
| [0015](0015-explanation-quality.md) | Explain observable outcomes with source evidence. |

Accepted records describe intended behavior. Verification sections include checks that still need automation.

Each record captures the reason for the decision, the behavior we expect, and how to verify it. When a decision changes, update the relevant record or add a new one. Link any superseded decision to its replacement and reconcile other affected records.
