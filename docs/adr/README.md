# Architecture decision records

| Record | Decision |
| --- | --- |
| [0001](0001-review-navigation.md) | Preserve review navigation and approval shortcuts across UI rewrites. |
| [0002](0002-progressive-flowgen.md) | Prepare source-linked flows one at a time, with a bounded first wait. |
| [0003](0003-chat-review-context.md) | Attach the review selection at send time and keep Chat readable while replies stream. |
| [0004](0004-space-v-approval-advance.md) | Advance through the review when Space or V approves an item. |
| [0005](0005-native-design-parity.md) | Use Storybook for visuals and shared rules for native-client behavior. |
| [0006](0006-personal-review-inbox.md) | Fetch the review inbox once and search, sort, and enrich it locally. |
| [0007](0007-overview-and-flow-explanations.md) | Explain the whole PR and each flow before the reviewer reads code. |
| [0008](0008-review-workspace-layout.md) | Keep the selected source beside the flow map and findings in Chat. |

Each record captures the reason for the decision, the behavior we expect, and how to verify it. When a decision changes, update the relevant record or add a new one. Link any superseded decision to its replacement and reconcile other affected records.
