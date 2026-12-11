use super::{pi, Result};
use serde::Deserialize;
use serde_json::json;
use sha2::{Digest, Sha256};
use std::{collections::HashMap, fs, io::Write, path::Path, sync::atomic::AtomicBool};

pub struct Input {
    pub key: String,
    description: String,
}

impl Input {
    pub fn from_description(description: &str) -> Option<Self> {
        let description = description.trim();
        if description.is_empty() {
            return None;
        }
        Some(Self {
            key: format!("{:x}", Sha256::digest(description.as_bytes())),
            description: description.chars().take(1800).collect(),
        })
    }
}

pub type Summaries = HashMap<String, Option<String>>;

fn cache_dir(state: &Path) -> std::path::PathBuf {
    state.join("home-pr-summaries-v1")
}

pub fn cached(state: &Path, inputs: &[std::sync::Arc<Input>]) -> Summaries {
    let dir = cache_dir(state);
    inputs
        .iter()
        .filter_map(|input| {
            let bytes = fs::read(dir.join(&input.key)).ok()?;
            let summary = serde_json::from_slice(&bytes).ok()?;
            Some((input.key.clone(), summary))
        })
        .collect()
}

#[derive(Deserialize)]
struct Draft {
    id: usize,
    summary: Option<String>,
}

fn parse(text: &str, inputs: &[std::sync::Arc<Input>]) -> Result<Summaries> {
    let text = text.trim();
    let text = text
        .strip_prefix("```json")
        .and_then(|s| s.strip_suffix("```"))
        .unwrap_or(text);
    let drafts: Vec<Draft> = serde_json::from_str(text).map_err(|e| e.to_string())?;
    let mut summaries = Summaries::new();
    for draft in drafts {
        let input = inputs
            .get(draft.id)
            .ok_or("Pi returned an unknown description ID.")?;
        let summary = draft
            .summary
            .map(|text| text.split_whitespace().collect::<Vec<_>>().join(" "));
        if summary
            .as_ref()
            .is_some_and(|text| text.is_empty() || text.chars().count() > 320)
        {
            return Err("Pi returned a summary outside the display length.".into());
        }
        if summaries.insert(input.key.clone(), summary).is_some() {
            return Err("Pi returned a duplicate description ID.".into());
        }
    }
    if summaries.len() != inputs.len() {
        return Err("Pi omitted a pull request description.".into());
    }
    Ok(summaries)
}

pub fn generate(
    state: &Path,
    inputs: &[std::sync::Arc<Input>],
    cancel: &AtomicBool,
) -> Result<Summaries> {
    let descriptions: Vec<_> = inputs
        .iter()
        .enumerate()
        .map(|(id, input)| json!({"id": id, "description": input.description}))
        .collect();
    let summaries = parse(
        &pi::summarize_descriptions(&json!(descriptions), cancel)?,
        inputs,
    )?;
    let dir = cache_dir(state);
    let save = || -> std::result::Result<(), Box<dyn std::error::Error>> {
        fs::create_dir_all(&dir)?;
        for (key, summary) in &summaries {
            let mut file = tempfile::NamedTempFile::new_in(&dir)?;
            serde_json::to_writer(&mut file, summary)?;
            file.flush()?;
            file.persist(dir.join(key))?;
        }
        Ok(())
    };
    if let Err(error) = save() {
        eprintln!("Could not save Home PR summaries: {error}");
    }
    Ok(summaries)
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::Arc;

    #[test]
    fn descriptions_have_revision_specific_cache_keys_and_use_only_valid_batch_replies() {
        assert!(Input::from_description("  ").is_none());
        let original = Arc::new(Input::from_description("Add document publishing").unwrap());
        let edited =
            Arc::new(Input::from_description("Add document publishing and notifications").unwrap());
        assert_ne!(original.key, edited.key);
        let inputs = [original, edited];
        let summaries = parse(
            r#"[{"id":1,"summary":null},{"id":0,"summary":"People can publish documents."}]"#,
            &inputs,
        )
        .unwrap();
        assert_eq!(
            summaries[&inputs[0].key].as_deref(),
            Some("People can publish documents.")
        );
        assert_eq!(summaries[&inputs[1].key], None);
        assert!(parse(r#"[{"id":1,"summary":null}]"#, &inputs).is_err());
        assert!(parse(
            r#"[{"id":1,"summary":null},{"id":1,"summary":null}]"#,
            &inputs
        )
        .is_err());
    }
}
