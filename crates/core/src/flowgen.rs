//! Deterministic FlowGen rules. Clients supply immutable Git data.
mod diagram;
pub use diagram::{authored_groups, resolve_graph, Side};
mod automatic;
pub use automatic::{generate, is_module, Change};
