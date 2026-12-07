use serde::{Deserialize, Serialize};
use std::{
    fs,
    io::{self, Write},
    path::Path,
};

#[derive(Clone, Serialize, Deserialize)]
pub(crate) struct Recent {
    pub mode: String,
    pub value: String,
    pub title: String,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub base: Option<String>,
}

pub(crate) fn read_recent(dir: &Path) -> io::Result<Vec<Recent>> {
    match fs::read(dir.join("recent-selections.json")) {
        Ok(raw) => Ok(serde_json::from_slice(&raw)?),
        Err(e) if e.kind() == io::ErrorKind::NotFound => Ok(vec![]),
        Err(e) => Err(e),
    }
}
pub(crate) fn remember_recent(dir: &Path, mut entry: Recent) -> io::Result<()> {
    let lock = fs::OpenOptions::new()
        .read(true)
        .write(true)
        .create(true)
        .truncate(false)
        .open(dir.join("recent-selections.lock"))?;
    fs2::FileExt::lock_exclusive(&lock)?;
    let mut items = read_recent(dir)?;
    if entry.title.is_empty() {
        entry.title = items.iter()
            .find(|r| r.mode == entry.mode && r.value == entry.value)
            .map(|r| r.title.clone())
            .filter(|title| !title.is_empty())
            .unwrap_or_else(|| format!("Pull request #{}", entry.value));
    }
    items.retain(|r| r.mode != entry.mode || r.value != entry.value);
    items.insert(0, entry);
    let mut pending = tempfile::NamedTempFile::new_in(dir)?;
    serde_json::to_writer_pretty(&mut pending, &items)?;
    pending.flush()?;
    pending.persist(dir.join("recent-selections.json"))?;
    Ok(())
}
pub(crate) fn fuzzy<'a>(query: &str, options: &'a [String]) -> Vec<&'a str> {
    let query: String = query
        .to_lowercase()
        .chars()
        .filter(|c| !c.is_whitespace())
        .collect();
    let mut list = Vec::new();
    for (i, name) in options.iter().enumerate() {
        let folded = name.to_lowercase();
        let mut chars = folded.chars().enumerate();
        let mut first = None;
        let mut last = 0;
        if query.chars().all(|q| {
            if let Some((pos, _)) = chars.find(|(_, c)| *c == q) {
                first.get_or_insert(pos);
                last = pos;
                true
            } else {
                false
            }
        }) {
            list.push((
                !folded.contains(&query),
                last - first.unwrap_or(0),
                i,
                name.as_str(),
            ));
        }
    }
    list.sort_unstable();
    list.into_iter().map(|(_, _, _, name)| name).collect()
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn branch_ranking_prefers_contiguous_then_input_order() {
        let options = [
            "feat/einvoice-error-checklist-model",
            "feat/einvcheck",
            "other",
        ]
        .map(String::from);
        assert_eq!(
            fuzzy("EINV CHECK", &options),
            [options[1].as_str(), options[0].as_str()]
        );
        assert_eq!(fuzzy("", &options), options);
        assert!(fuzzy("absent", &options).is_empty());
    }
    #[test]
    fn simultaneous_recent_updates_merge_and_bad_state_is_preserved() {
        let folder = tempfile::tempdir().unwrap();
        let dir = folder.path();
        std::thread::scope(|scope| {
            for n in 1..=12 {
                scope.spawn(move || {
                    remember_recent(
                        dir,
                        Recent {
                            mode: "pr".into(),
                            value: n.to_string(),
                            title: n.to_string(),
                            base: None,
                        },
                    )
                    .unwrap()
                });
            }
        });
        let mut values = read_recent(dir)
            .unwrap()
            .into_iter()
            .map(|r| r.value)
            .collect::<Vec<_>>();
        values.sort();
        assert_eq!(values, ["1", "10", "11", "12", "2", "3", "4", "5", "6", "7", "8", "9"]);
        let state = dir.join("recent-selections.json");
        fs::write(&state, b"{invalid").unwrap();
        assert!(remember_recent(
            dir,
            Recent {
                mode: "pr".into(),
                value: "9".into(),
                title: "ninth".into(),
                base: None,
            }
        )
        .is_err());
        assert_eq!(fs::read(state).unwrap(), b"{invalid");
    }
}
