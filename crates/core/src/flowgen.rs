//! Deterministic FlowGen rules. Clients supply immutable Git data.
mod diagram;
pub use diagram::{authored_groups, resolve_graph, Side};
mod automatic;
pub use automatic::{generate, is_module, Change};

/// Opening a review and starting its first worker share one clock.
pub const FIRST_WAIT: std::time::Duration = std::time::Duration::from_secs(60);

pub fn first_remaining(elapsed: std::time::Duration) -> std::time::Duration {
    FIRST_WAIT.saturating_sub(elapsed)
}

#[test]
fn first_budget_includes_checkout_planning_and_validation() {
    use std::time::Duration;
    assert_eq!(first_remaining(Duration::from_secs(41)), Duration::from_secs(19));
    assert!(first_remaining(FIRST_WAIT).is_zero());
    assert!(first_remaining(Duration::from_secs(240)).is_zero());
}
