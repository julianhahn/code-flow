/// ACP model IDs may carry an effort suffix, e.g. model[medium].
pub fn model_parts(id: &str) -> (&str, Option<&str>) {
    match id.strip_suffix(']').and_then(|v| v.rsplit_once('[')) {
        Some((model, effort)) if !model.is_empty() && !effort.is_empty() => (model, Some(effort)),
        _ => (id, None),
    }
}

/// Keep explicit choices, including custom adapters without a model catalog.
/// Prefer the provider's first compatible entry when the configured model is absent.
pub fn session_fallback<'a>(current: &str, offered: &[&'a str]) -> Option<&'a str> {
    let (model, effort) = model_parts(current);
    if model.is_empty() || offered.iter().any(|id| model_parts(id).0 == model) {
        return None;
    }
    offered.iter().copied().find(|id| model_parts(id).1 == effort)
        .or_else(|| offered.first().copied())
}

#[test]
fn respects_the_catalog_and_retains_effort() {
    let options = ["one[low]", "one[medium]", "two[medium]"];
    assert_eq!(session_fallback("other[medium]", &options), Some("one[medium]"));
    assert_eq!(session_fallback("one[medium]", &options), None);
    assert_eq!(session_fallback("one", &options), None);
    assert_eq!(session_fallback("custom", &[]), None);
    assert_eq!(session_fallback("other[high]", &options), Some("one[low]"));
    assert_eq!(model_parts("one[medium]"), ("one", Some("medium")));
}
