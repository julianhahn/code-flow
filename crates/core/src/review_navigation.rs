//! Call order and review traversal shared by native clients.
use crate::review_layout::Graph;
use std::collections::HashMap;

/// Locations are (flow, sequence column, call depth, node index). The authored
/// node array need not be in the order the reviewer reads the diagram.
pub fn next_changed_box(
    mut locations: Vec<(usize, usize, usize, usize)>,
    current: Option<(usize, usize)>,
) -> Option<(usize, usize)> {
    locations.sort_unstable();
    let next = current
        .and_then(|location| {
            locations
                .iter()
                .position(|&(group, _, _, node)| (group, node) == location)
        })
        .map_or(0, |index| index + 1);
    let &(group, _, _, node) = locations.get(next).or_else(|| locations.first())?;
    Some((group, node))
}

#[derive(Default)]
pub struct BoxNavigation {
    calls: Vec<Vec<usize>>,
    pub review_order: Vec<usize>,
    pub first: Option<usize>,
}

impl BoxNavigation {
    pub fn new(graph: &Graph) -> Self {
        let nodes = &graph.nodes;
        let ids: HashMap<_, _> = nodes
            .iter()
            .enumerate()
            .map(|(i, n)| (n.id.as_str(), i))
            .collect();
        let mut calls = vec![Vec::new(); nodes.len()];
        let mut successors = vec![Vec::new(); nodes.len()];
        for edge in &graph.edges {
            let (a, b) = (ids[edge.from.as_str()], ids[edge.to.as_str()]);
            if matches!(edge.kind.as_str(), "call" | "handoff" | "sequence") {
                successors[a].push((edge.from_anchor.unwrap_or(usize::MAX), b));
            }
            if matches!(edge.kind.as_str(), "call" | "handoff") && a != b && !calls[a].contains(&b)
            {
                calls[a].push(b);
            }
        }
        let review_order = review_order(graph, successors);
        let first = review_order.first().copied();
        Self {
            calls,
            review_order,
            first,
        }
    }

    pub fn next_pending(
        &self,
        current: Option<usize>,
        pending: impl Fn(usize) -> bool,
    ) -> Option<usize> {
        let start = current
            .and_then(|current| self.review_order.iter().position(|&i| i == current))
            .map_or(0, |index| index + 1);
        let (before, after) = self.review_order.split_at(start);
        after
            .iter()
            .chain(before)
            .copied()
            .find(|&node| pending(node))
    }

    pub fn pending_callee(
        &self,
        caller: usize,
        approved: bool,
        pending: impl Fn(usize) -> bool,
    ) -> Option<usize> {
        if !approved {
            return None;
        }
        self.calls
            .get(caller)?
            .iter()
            .copied()
            .find(|&i| pending(i))
    }
}

fn review_order(graph: &Graph, mut successors: Vec<Vec<(usize, usize)>>) -> Vec<usize> {
    let position = |index: usize| {
        let node = &graph.nodes[index];
        (node.depth, node.sequence, index)
    };
    for edges in &mut successors {
        edges.sort_unstable_by_key(|&(step, target)| (step, position(target)));
    }
    let mut roots: Vec<_> = (0..graph.nodes.len()).collect();
    roots.sort_unstable_by_key(|&index| position(index));
    let mut visited = vec![false; roots.len()];
    let mut order = Vec::with_capacity(roots.len());
    // Review each entry point and its calls before moving to the next entry.
    // Shared callees are visited once, even if a later entry also calls them.
    for root in roots {
        if visited[root] {
            continue;
        }
        let mut pending = vec![root];
        while let Some(node) = pending.pop() {
            if !std::mem::replace(&mut visited[node], true) {
                order.push(node);
                pending.extend(successors[node].iter().rev().map(|&(_, target)| target));
            }
        }
    }
    order
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct ReviewStop {
    pub flow: Option<usize>,
    pub item: usize,
    pub evidence: bool,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct ReviewCursor {
    pub stop: ReviewStop,
    pub step: usize,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum NavigationUnit {
    Item,
    Step,
    Flow,
}

/// Follow the ordered stops supplied by the comparison, preserving exact reverse traversal.
pub fn navigate_review(
    cursor: ReviewCursor,
    backward: bool,
    unit: NavigationUnit,
    stops: impl FnOnce() -> Vec<ReviewStop>,
    step_count: impl Fn(usize) -> usize,
) -> Option<ReviewCursor> {
    if unit == NavigationUnit::Step {
        let step = if backward {
            cursor.step.checked_sub(1)
        } else {
            cursor.step.checked_add(1).filter(|&step| step < step_count(cursor.stop.item))
        };
        if let Some(step) = step {
            return Some(ReviewCursor { step, ..cursor });
        }
    }

    let stops = stops();
    let switches_flow = unit == NavigationUnit::Flow;
    let current = stops.iter().position(|stop| {
        if switches_flow { stop.flow == cursor.stop.flow } else { *stop == cursor.stop }
    })?;
    let eligible = |stop: &&ReviewStop| !switches_flow || stop.flow != cursor.stop.flow;
    let mut stop = if backward {
        stops[..current].iter().rev().find(eligible)
    } else {
        stops[current + 1..].iter().find(eligible)
    }?;
    if switches_flow {
        stop = stops.iter().find(|candidate| candidate.flow == stop.flow)?;
    }
    let step = if backward && unit == NavigationUnit::Step {
        step_count(stop.item).saturating_sub(1)
    } else {
        0
    };
    Some(ReviewCursor { stop: *stop, step })
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn cursor_navigation_reverses_across_steps_evidence_and_flows() {
        let stops = [
            ReviewStop { flow: Some(0), item: 0, evidence: false },
            ReviewStop { flow: Some(0), item: 2, evidence: true },
            ReviewStop { flow: Some(1), item: 1, evidence: false },
            ReviewStop { flow: Some(1), item: 2, evidence: true },
        ];
        let count = |item| [3, 2, 0][item];
        let start = ReviewCursor { stop: stops[0], step: 2 };
        let next = navigate_review(start, false, NavigationUnit::Step, || stops.to_vec(), count).unwrap();
        assert_eq!(next, ReviewCursor { stop: stops[1], step: 0 });
        assert_eq!(navigate_review(next, true, NavigationUnit::Step, || stops.to_vec(), count), Some(start));
        let next = navigate_review(next, false, NavigationUnit::Step, || stops.to_vec(), count).unwrap();
        assert_eq!(next.stop, stops[2]);
        assert_eq!(
            navigate_review(next, true, NavigationUnit::Flow, || stops.to_vec(), count),
            Some(ReviewCursor { stop: stops[0], step: 0 }),
        );
        let last = ReviewCursor { stop: stops[3], step: 0 };
        assert_eq!(navigate_review(last, false, NavigationUnit::Item, || stops.to_vec(), count), None);
    }


    #[test]
    fn changed_box_queue_follows_the_drawing_and_crosses_flow_boundaries() {
        let pending = vec![(1, 0, 0, 0), (0, 1, 0, 0), (0, 0, 2, 1), (0, 0, 0, 2)];
        assert_eq!(next_changed_box(pending.clone(), None), Some((0, 2)));
        assert_eq!(
            next_changed_box(pending.clone(), Some((0, 2))),
            Some((0, 1))
        );
        assert_eq!(
            next_changed_box(pending.clone(), Some((0, 0))),
            Some((1, 0))
        );
        assert_eq!(next_changed_box(pending, Some((1, 0))), Some((0, 2)));
        assert_eq!(
            next_changed_box(vec![(1, 3, 1, 4)], Some((0, 2))),
            Some((1, 4))
        );
        assert_eq!(next_changed_box(Vec::new(), None), None);
    }

    #[test]
    fn caller_hint_follows_only_pending_direct_calls_and_handoffs() {
        let ids = ["entry", "first", "handoff", "deeper", "sequenced"];
        let edges = [
            ["call", "entry", "first"],
            ["handoff", "entry", "handoff"],
            ["return", "first", "entry"],
            ["response", "handoff", "entry"],
            ["call", "first", "deeper"],
            ["sequence", "entry", "sequenced"],
        ];
        let graph: Graph = serde_json::from_value(json!({
            "nodes": ids.map(|id| json!({"id":id, "title":id, "layer":"", "file":"f",
                "sequence":0, "depth":0, "anchors":[]})),
            "edges": edges.map(|[kind, from, to]| json!({"kind":kind, "from":from, "to":to, "label":""}))
        }))
        .unwrap();
        let nav = BoxNavigation::new(&graph);
        let mut pending = [false, true, true, true, true];
        assert_eq!(nav.pending_callee(0, false, |i| pending[i]), None);
        assert_eq!(nav.pending_callee(0, true, |i| pending[i]), Some(1));
        pending[1] = false;
        assert_eq!(nav.pending_callee(0, true, |i| pending[i]), Some(2));
        pending[2] = false;
        assert_eq!(nav.pending_callee(0, true, |i| pending[i]), None);
        assert_eq!(nav.pending_callee(1, true, |i| pending[i]), Some(3));
        assert_eq!(nav.pending_callee(1, true, |i| i == 0), None);
        assert_eq!(nav.pending_callee(2, true, |i| i == 0), None);
    }

    #[test]
    fn follows_calls_and_handoffs_in_review_order() {
        let nodes = [
            ("replace", 3, 2),
            ("ui", 0, 0),
            ("rpc", 0, 1),
            ("api", 2, 0),
            ("choose", 2, 1),
            ("lookup", 0, 2),
            ("resume", 1, 2),
            ("nested", 4, 3),
            ("another entry", 6, 0),
        ];
        let edges = [
            ("call", "ui", "rpc"),
            ("handoff", "rpc", "api"),
            ("response", "api", "rpc"),
            ("call", "api", "choose"),
            ("call", "choose", "replace"),
            ("call", "choose", "resume"),
            ("return", "lookup", "choose"),
            ("call", "replace", "nested"),
        ];
        let graph: Graph = serde_json::from_value(json!({
            "nodes": nodes.map(|(id,sequence,depth)| json!({"id":id,"title":id,"file":"f","layer":"",
                "sequence":sequence,"depth":depth,"anchors":[]})),
            "edges": edges.map(|(kind,from,to)| json!({"from":from,"to":to,"label":"","kind":kind}))
        })).unwrap();
        let nav = BoxNavigation::new(&graph);
        assert_eq!(nav.first, Some(1));
        assert_eq!(nav.review_order, [1, 2, 3, 4, 6, 0, 7, 8, 5]);
    }

    #[test]
    fn discount_review_finishes_each_entry_before_following_the_next_entry() {
        let nodes = [
            ("hint", 0, 0),
            ("eligibility", 0, 1),
            ("pdf", 1, 0),
            ("prepare", 1, 1),
            ("total", 1, 2),
            ("split", 2, 2),
            ("label", 2, 3),
            ("updated", 3, 2),
            ("add output", 4, 0),
        ];
        let edges = [
            ("call", "hint", "eligibility", 2),
            ("return", "eligibility", "hint", 0),
            ("return", "eligibility", "prepare", 0),
            ("call", "pdf", "prepare", 0),
            ("call", "prepare", "updated", 7),
            ("call", "prepare", "split", 6),
            ("call", "prepare", "total", 5),
            ("call", "prepare", "eligibility", 0),
            ("call", "split", "label", 6),
        ];
        let graph: Graph = serde_json::from_value(json!({
            "nodes": nodes.map(|(id, sequence, depth)| json!({
                "id": id, "title": id, "layer": "", "file": "f", "sequence": sequence,
                "depth": depth, "anchors": []
            })),
            "edges": edges.map(|(kind, from, to, anchor)| json!({
                "kind": kind, "from": from, "to": to, "label": "", "fromAnchor": anchor
            }))
        }))
        .unwrap();
        let nav = BoxNavigation::new(&graph);
        assert_eq!(nav.review_order, [0, 1, 2, 3, 4, 5, 6, 7, 8]);
        assert_eq!(
            nav.next_pending(Some(2), |node| [3, 5].contains(&node)),
            Some(3)
        );
        assert_eq!(nav.next_pending(Some(7), |node| node == 2), Some(2));
    }
}
