use anyhow::{anyhow, bail, ensure, Result};
use regex::Regex;
use serde_json::{json, Value};
use std::collections::{HashMap, HashSet};
use std::ops::Range;

#[derive(Clone, Copy, PartialEq, Eq, Hash)]
pub enum Side {
    Base,
    Head,
}

impl Side {
    fn parse(value: &Value) -> Result<Self> {
        match value.as_str() {
            Some("base") => Ok(Self::Base),
            Some("head") => Ok(Self::Head),
            _ if value.is_null() => Ok(Self::Head),
            _ => bail!("Unknown anchor side: {value}"),
        }
    }

    fn name(self) -> &'static str {
        match self {
            Self::Base => "base",
            Self::Head => "head",
        }
    }
}

pub(super) fn path(value: &Value) -> Result<&str> {
    let path = value.as_str().unwrap_or_default();
    let drive = path
        .as_bytes()
        .get(0..3)
        .is_some_and(|p| p[0].is_ascii_alphabetic() && p[1..] == *b":/");
    ensure!(
        !drive
            && !path.contains(['\\', '\0'])
            && !path.split('/').any(|p| matches!(p, "" | "." | "..")),
        "Expected a repository-relative source file: {value}"
    );
    Ok(path)
}

pub(super) fn text<'a>(value: &'a Value, label: &str) -> Result<&'a str> {
    value
        .as_str()
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .ok_or_else(|| anyhow!("Missing {label}"))
}

pub(super) fn optional_array<'a>(value: &'a Value, label: &str) -> Result<&'a [Value]> {
    if value.is_null() {
        return Ok(&[]);
    }
    value
        .as_array()
        .map(Vec::as_slice)
        .ok_or_else(|| anyhow!("Expected an array of {label}"))
}

fn symbol_scope(lines: &[&str], symbol: Option<&str>, file: &str) -> Result<Range<usize>> {
    let Some(symbol) = symbol.filter(|s| !s.is_empty()) else {
        return Ok(0..lines.len());
    };
    let name = regex::escape(symbol);
    let declaration = Regex::new(&format!(
        r"(function\s+{name}\b|^\s*(?:async\s+)?{name}\s*\(|(?:const|let|var)\s+{name}\s*=|{name}:\s)"
    ))?;
    let start = lines
        .iter()
        .position(|line| declaration.is_match(line))
        .ok_or_else(|| anyhow!("Unknown symbol {symbol} in {file}"))?;
    let (mut parens, mut braces, mut body, mut parameters) = (0, 0, false, false);
    for (offset, line) in lines[start..].iter().enumerate() {
        for ch in line.chars() {
            match ch {
                '(' if !body => {
                    parens += 1;
                    parameters = true;
                }
                ')' if !body => parens -= 1,
                '{' if parens == 0 => {
                    braces += 1;
                    body = true;
                }
                '}' if body => {
                    braces -= 1;
                    if braces == 0 {
                        return Ok(start..start + offset + 1);
                    }
                }
                _ => {}
            }
        }
        if !body
            && parameters
            && parens == 0
            && (line.contains("=>") || line.trim_end().ends_with(';'))
        {
            return Ok(start..start + offset + 1);
        }
    }
    Ok(start..lines.len())
}

struct Sources<F> {
    source: F,
    blobs: HashMap<(Side, String), String>,
}

impl<F: FnMut(&str, Side) -> Result<String>> Sources<F> {
    fn locate(&mut self, file: &str, spec: &Value, symbol: Option<&str>) -> Result<Value> {
        let side = Side::parse(&spec["side"])?;
        let key = (side, file.to_owned());
        if !self.blobs.contains_key(&key) {
            self.blobs.insert(key.clone(), (self.source)(file, side)?);
        }
        let lines: Vec<_> = self.blobs[&key]
            .split('\n')
            .map(|s| s.strip_suffix('\r').unwrap_or(s))
            .collect();
        let needle = text(&spec["text"], &format!("source text for {file}"))?;
        let hits: Vec<_> = symbol_scope(&lines, symbol, file)?
            .filter(|&i| lines[i].trim().contains(needle))
            .collect();
        ensure!(
            !hits.is_empty() && (!spec["nth"].is_null() || hits.len() == 1),
            "Anchor in {file} matched {} lines: {needle}",
            hits.len()
        );
        let nth = if spec["nth"].is_null() {
            1
        } else {
            spec["nth"].as_u64().unwrap_or(0)
        };
        let idx = usize::try_from(nth)
            .ok()
            .and_then(|n| n.checked_sub(1))
            .and_then(|n| hits.get(n))
            .ok_or_else(|| anyhow!("Anchor occurrence out of range in {file}: {needle}"))?;
        Ok(json!({"line": idx + 1, "side": side.name(), "source": lines[*idx]}))
    }
}

fn summary(step: &Value, title: &str) -> Result<Option<String>> {
    use std::sync::LazyLock;
    static PREFIX: LazyLock<Regex> =
        LazyLock::new(|| Regex::new(r"^[A-Za-z0-9_$.]+(?:\(\))? · ").unwrap());
    let normalize = |value: &str| value.trim_end_matches(['.', '!', '?']).to_lowercase();
    for (i, value) in [
        &step["summary"],
        &step["review"]["purpose"],
        &step["purpose"],
    ]
    .into_iter()
    .enumerate()
    {
        if value.is_null() {
            continue;
        }
        let content = value
            .as_str()
            .ok_or_else(|| anyhow!("Invalid summary in {}", step["id"]))?;
        let sentence = content.split_whitespace().collect::<Vec<_>>().join(" ");
        let sentence = if i == 0 {
            sentence.as_str()
        } else {
            PREFIX
                .find(&sentence)
                .map_or(sentence.as_str(), |m| &sentence[m.end()..])
        };
        if !sentence.is_empty() && normalize(sentence) != normalize(title) {
            return Ok(Some(sentence.into()));
        }
    }
    Ok(None)
}

pub fn resolve_graph(
    def: &Value,
    read_source: impl FnMut(&str, Side) -> Result<String>,
    changed: &HashSet<&str>,
) -> Result<Value> {
    let mut sources = Sources {
        source: read_source,
        blobs: HashMap::new(),
    };
    resolve_with_sources(def, &mut sources, changed)
}

fn resolve_with_sources<F: FnMut(&str, Side) -> Result<String>>(
    def: &Value,
    sources: &mut Sources<F>,
    changed: &HashSet<&str>,
) -> Result<Value> {
    let steps = optional_array(&def["steps"], "Flowgen steps")?;
    ensure!(!steps.is_empty(), "Expected Flowgen steps");
    let (mut counts, mut cells, mut nodes) = (HashMap::new(), HashSet::new(), Vec::new());
    for step in steps {
        let id = text(&step["id"], "node id")?;
        let file = path(&step["file"])?;
        let position = |name, index| {
            let value = step
                .get(name)
                .filter(|v| !v.is_null())
                .unwrap_or(&step["grid"][index]);
            value
                .as_u64()
                .filter(|n| *n <= 4096)
                .ok_or_else(|| anyhow!("Invalid Flowgen position for {id}"))
        };
        let (sequence, depth) = (position("sequence", 0usize)?, position("depth", 1usize)?);
        ensure!(
            !counts.contains_key(id) && cells.insert((sequence, depth)),
            "Repeated node id or grid position: {id}"
        );
        let layer = if step["layer"].is_null() {
            ""
        } else {
            step["layer"]
                .as_str()
                .ok_or_else(|| anyhow!("Invalid layer in {id}"))?
        };
        let anchors = optional_array(&step["anchors"], "anchors")?;
        ensure!(!anchors.is_empty(), "No anchors in {id}");
        let mut statements = Vec::new();
        for anchor in anchors {
            let string_spec;
            let spec = if let Some(needle) = anchor.as_str() {
                string_spec = json!({"text": needle});
                &string_spec
            } else {
                anchor
            };
            let mut statement = sources.locate(file, spec, step["symbol"].as_str())?;
            let kind = spec["kind"].as_str().unwrap_or("step");
            ensure!(
                spec["kind"].is_null()
                    || matches!(
                        spec["kind"].as_str(),
                        Some("step" | "call" | "return" | "if" | "ok" | "error" | "write")
                    ),
                "Unknown anchor kind in {id}: {}",
                spec["kind"]
            );
            let related = optional_array(&spec["related"], "related changes")?
                .iter()
                .map(|item| {
                    let file = path(&item["file"])?;
                    ensure!(
                        changed.contains(file),
                        "Unknown related changed file: {file}"
                    );
                    let label = text(&item["label"], "related change description")?;
                    ensure!(
                        item["line"].is_null(),
                        "Use source text to verify related line in {file}"
                    );
                    let mut reference = if item["text"].as_str().is_some_and(|s| !s.is_empty()) {
                        sources.locate(file, item, None)?
                    } else {
                        json!({})
                    };
                    reference["file"] = json!(file);
                    reference["label"] = json!(label);
                    Ok(reference)
                })
                .collect::<Result<Vec<_>>>()?;
            let show = if spec["show"].is_null() {
                &statement["source"]
            } else {
                &spec["show"]
            };
            statement["show"] = json!(text(show, "statement")?);
            statement["kind"] = json!(kind);
            statement["related"] = json!(related);
            statements.push(statement);
        }
        counts.insert(id, statements.len());
        let title = if step["title"].is_null() {
            id
        } else {
            text(&step["title"], "node title")?
        };
        let mut node = json!({"id":id,"title":title,"layer":layer,"file":file,"sequence":sequence,"depth":depth,"anchors":statements});
        if let Some(summary) = summary(step, title)? {
            node["summary"] = json!(summary);
        }
        nodes.push(node);
    }
    let edges = optional_array(&def["edges"], "edges")?
        .iter()
        .map(|edge| {
            let from = edge["from"].as_str().unwrap_or_default();
            let to = edge["to"].as_str().unwrap_or_default();
            ensure!(
                counts.contains_key(from) && counts.contains_key(to),
                "Unknown edge endpoint: {from} → {to}"
            );
            let kind = edge.get("kind").map_or(Some("sequence"), Value::as_str);
            ensure!(
                matches!(
                    kind,
                    Some("call" | "return" | "handoff" | "response" | "sequence")
                ),
                "Unknown Flowgen edge kind: {}",
                edge["kind"]
            );
            let label = edge
                .get("label")
                .map_or(Some(""), Value::as_str)
                .ok_or_else(|| anyhow!("Expected an edge label for {from}"))?;
            let mut result = json!({"from":from,"to":to,"kind":kind,"label":label});
            if let Some(anchor) = edge.get("fromAnchor") {
                ensure!(
                    anchor.as_u64().is_some_and(|n| n < counts[from] as u64),
                    "Invalid fromAnchor for {from} → {to}: {anchor}"
                );
                result["fromAnchor"] = anchor.clone();
            }
            Ok(result)
        })
        .collect::<Result<Vec<_>>>()?;
    Ok(json!({"nodes":nodes,"edges":edges}))
}

pub fn authored_groups(
    definitions: &Value,
    manifest: &[&str],
    read_source: impl FnMut(&str, Side) -> Result<String>,
) -> Result<Vec<Value>> {
    let definitions = optional_array(definitions, "authored flows")?;
    ensure!(!definitions.is_empty(), "Missing authored flows");
    let paths: HashSet<_> = manifest.iter().copied().collect();
    let mut sources = Sources {
        source: read_source,
        blobs: HashMap::new(),
    };
    let mut owned = HashSet::new();
    let mut groups = Vec::new();
    for def in definitions {
        let title = text(&def["title"], "flow title")?;
        let graph = resolve_with_sources(def, &mut sources, &paths)?;
        let mut steps = Vec::new();
        let mut touches = false;
        for step in optional_array(&def["steps"], "steps")? {
            let file = path(&step["file"])?;
            let mut candidates = vec![file];
            for v in optional_array(&step["review"]["files"], "review files")? {
                candidates.push(path(v)?);
            }
            for anchor in optional_array(&step["anchors"], "anchors")? {
                for item in optional_array(&anchor["related"], "related changes")? {
                    candidates.push(path(&item["file"])?);
                }
            }
            let mut files = Vec::new();
            for candidate in candidates {
                ensure!(
                    candidate == file || paths.contains(candidate),
                    "Unknown supporting change: {candidate}"
                );
                if paths.contains(candidate) {
                    touches = true;
                    if owned.insert(candidate) {
                        files.push(candidate);
                    }
                }
            }
            if !files.is_empty() {
                let purpose = step["title"]
                    .as_str()
                    .unwrap_or_else(|| step["id"].as_str().unwrap_or_default());
                steps.push(json!({"node":step["id"],"purpose":purpose,"files":files}));
            }
        }
        ensure!(
            touches,
            "Flow has no changed source or supporting file: {title}"
        );
        let mut group = json!({"title":title,"steps":steps,"graph":graph});
        if let Some(description) = def["description"]
            .as_str()
            .map(str::trim)
            .filter(|s| !s.is_empty())
        {
            group["description"] = json!(description);
        }
        groups.push(group);
    }
    let missing: Vec<_> = manifest.iter().filter(|p| !owned.contains(**p)).collect();
    if !missing.is_empty() {
        groups.push(json!({"title":"Unassigned changes","steps":[{"purpose":"Review remaining files","files":missing}]}));
    }
    Ok(groups)
}
