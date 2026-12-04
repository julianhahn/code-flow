use super::diagram::{optional_array, path, resolve_graph, text};
use super::Side;
use anyhow::{ensure, Result};
use regex::Regex;
use serde_json::{json, Value};
use std::collections::{BTreeMap, BTreeSet, HashMap, HashSet};
use std::sync::LazyLock;

pub struct Change {
    pub path: String,
    pub old_path: String,
}

struct Pending<'a>(Vec<&'a Change>);

impl<'a> Pending<'a> {
    fn take(&mut self, matches: impl Fn(&str) -> bool) -> Vec<&'a str> {
        let mut files = Vec::new();
        self.0.retain(|file| {
            if matches(&file.path) || (file.old_path != file.path && matches(&file.old_path)) {
                files.push(file.path.as_str());
                false
            } else {
                true
            }
        });
        files
    }
}

fn glob(pattern: &str) -> Result<Regex> {
    static TOKENS: LazyLock<Regex> = LazyLock::new(|| Regex::new(r"\*\*/|\*\*|\*|[^*]+").unwrap());
    ensure!(
        !pattern.is_empty(),
        "Expected a nonempty repository path pattern"
    );
    let mut regex = String::from("^");
    for token in TOKENS.find_iter(pattern).map(|item| item.as_str()) {
        match token {
            "**/" => regex.push_str("(?:.*/)?"),
            "**" => regex.push_str(".*"),
            "*" => regex.push_str("[^/]*"),
            literal => regex.push_str(&regex::escape(literal)),
        }
    }
    regex.push('$');
    Ok(Regex::new(&regex)?)
}

fn rule_flows(rules: &Value, remaining: &mut Pending<'_>, flows: &mut Vec<Value>) -> Result<()> {
    for group in rules
        .as_array()
        .ok_or_else(|| anyhow::anyhow!("Expected an array of Flowgen review groups"))?
    {
        let title = text(&group["title"], "flow title")?;
        let steps = group["steps"]
            .as_array()
            .ok_or_else(|| anyhow::anyhow!("Missing steps in {title}"))?;
        let mut matched = Vec::new();
        for step in steps {
            let purpose = text(&step["purpose"], "step purpose")?;
            let paths = optional_array(&step["paths"], "path patterns")?;
            ensure!(!paths.is_empty(), "Expected path patterns in {title}");
            let patterns = paths
                .iter()
                .map(|p| glob(text(p, "path pattern")?))
                .collect::<Result<Vec<_>>>()?;
            let files = remaining.take(|p| patterns.iter().any(|pattern| pattern.is_match(p)));
            if !files.is_empty() {
                matched.push(json!({"purpose": purpose, "files":files}));
            }
        }
        if !matched.is_empty() {
            flows.push(json!({"title":title,"steps":matched}));
        }
    }
    Ok(())
}

fn owned_paths(step: &Value) -> Result<HashSet<&str>> {
    let mut owned = HashSet::from([path(&step["file"])?]);
    for file in optional_array(&step["review"]["files"], "review files")? {
        owned.insert(path(file)?);
    }
    for anchor in optional_array(&step["anchors"], "anchors")? {
        for item in optional_array(&anchor["related"], "related changes")? {
            owned.insert(path(&item["file"])?);
        }
    }
    Ok(owned)
}

struct Projection<'a> {
    id: Option<&'a str>,
    column: Option<u64>,
    row: Option<u64>,
    patch: Value,
}

fn project(
    steps: &[Value],
    edges: &[Value],
    owned: &[HashSet<&str>],
    anchored: bool,
    remaining: &mut Pending<'_>,
) -> Vec<Value> {
    let mut cards = Vec::new();
    for (step, files) in steps.iter().zip(owned) {
        let files = remaining.take(|path| files.contains(path));
        if files.is_empty() {
            continue;
        }
        let statements = step["anchors"]
            .as_array()
            .into_iter()
            .flatten()
            .filter_map(|anchor| anchor["show"].as_str())
            .filter(|s| !s.is_empty())
            .collect::<Vec<_>>()
            .join(" · ");
        let purpose = [
            step["review"]["purpose"].as_str(),
            step["symbol"].as_str(),
            Some(statements.as_str()),
            step["id"].as_str(),
            step["file"].as_str(),
        ]
        .into_iter()
        .flatten()
        .find(|purpose| !purpose.is_empty())
        .unwrap_or_default();
        let mut patch = json!({"purpose":purpose,"files":files});
        if anchored {
            patch["node"] = step["id"].clone();
        }
        cards.push(Projection {
            id: step["id"].as_str().filter(|s| !s.is_empty()),
            column: step["sequence"]
                .as_u64()
                .or_else(|| step["grid"][0].as_u64()),
            row: step["depth"].as_u64().or_else(|| step["grid"][1].as_u64()),
            patch,
        });
    }
    if cards
        .iter()
        .any(|item| item.id.is_none() || item.column.is_none() || item.row.is_none())
    {
        return cards.into_iter().map(|card| card.patch).collect();
    }
    let indices: HashMap<_, _> = cards
        .iter()
        .enumerate()
        .map(|(i, card)| (card.id.unwrap(), i))
        .collect();
    let mut callers = HashMap::new();
    for edge in edges {
        let from = edge["from"]
            .as_str()
            .and_then(|id| indices.get(id))
            .copied();
        let to = edge["to"].as_str().and_then(|id| indices.get(id)).copied();
        let (Some(from), Some(to)) = (from, to) else {
            continue;
        };
        let label = edge["label"].as_str().filter(|s| !s.trim().is_empty());
        match edge["kind"].as_str() {
            Some("call")
                if cards[from].row.unwrap().checked_add(1) == cards[to].row
                    && !callers.contains_key(&to) =>
            {
                callers.insert(to, from);
                if let Some(label) = label {
                    cards[to].patch["call_label"] = json!(label);
                }
            }
            _ => {}
        }
    }
    for edge in edges {
        if edge["kind"] != "return" {
            continue;
        }
        let from = edge["from"]
            .as_str()
            .and_then(|id| indices.get(id))
            .copied();
        let to = edge["to"].as_str().and_then(|id| indices.get(id)).copied();
        if let (Some(from), Some(to), Some(label)) = (
            from,
            to,
            edge["label"].as_str().filter(|s| !s.trim().is_empty()),
        ) {
            if callers.get(&from) == Some(&to) {
                cards[from].patch["return_label"] = json!(label);
            }
        }
    }
    let mut order: Vec<_> = (0..cards.len()).collect();
    order.sort_by_key(|&i| cards[i].row);
    let mut depths = vec![0; cards.len()];
    for i in order {
        if let Some(&parent) = callers.get(&i) {
            depths[i] = depths[parent] + 1;
            cards[i].patch["parent"] = json!(parent);
        }
        cards[i].patch["depth"] = json!(depths[i]);
    }
    let mut columns = BTreeMap::<_, Vec<usize>>::new();
    for (i, card) in cards.iter().enumerate() {
        columns.entry(card.column.unwrap()).or_default().push(i);
    }
    let mut next = 0;
    for indices in columns.into_values() {
        let mut widths = HashMap::new();
        for i in indices {
            let offset = widths.entry(depths[i]).or_insert(0);
            cards[i].patch["sequence"] = json!(next + *offset);
            *offset += 1;
        }
        next += widths.into_values().max().unwrap_or(0);
    }
    cards.into_iter().map(|card| card.patch).collect()
}

/// Build the review bundle from pinned paths and blobs supplied by the host.
pub fn generate(
    merge: &str,
    head: &str,
    changes: &[Change],
    repository_rules: Option<&Value>,
    diagrams: &[Value],
    defaults: &Value,
    sources: &HashMap<String, String>,
    mut read_source: impl FnMut(&str, Side) -> Result<String>,
) -> Result<Value> {
    let mut remaining = Pending(changes.iter().collect());
    remaining.0.sort_by_key(|file| file.path.as_str());
    let mut flows = Vec::new();
    if let Some(rules) = repository_rules {
        rule_flows(rules, &mut remaining, &mut flows)?;
    }
    let changed: HashSet<_> = changes.iter().map(|file| file.path.as_str()).collect();
    let names: HashSet<_> = changes
        .iter()
        .flat_map(|file| [file.path.as_str(), file.old_path.as_str()])
        .collect();
    for def in diagrams {
        let Some(title) = def["title"].as_str().filter(|s| !s.is_empty()) else {
            continue;
        };
        let Some(steps) = def["steps"].as_array() else {
            continue;
        };
        let anchored = steps.iter().any(|step| {
            step["anchors"]
                .as_array()
                .is_some_and(|anchors| !anchors.is_empty())
        });
        let owned = steps.iter().map(owned_paths).collect::<Result<Vec<_>>>()?;
        let projected = project(
            steps,
            optional_array(&def["edges"], "edges")?,
            &owned,
            anchored,
            &mut remaining,
        );
        let shared = anchored
            && owned
                .iter()
                .any(|paths| paths.iter().any(|path| names.contains(path)));
        if projected.is_empty() && !shared {
            continue;
        }
        let mut flow = json!({"title":title,"steps":projected});
        if anchored {
            flow["graph"] = resolve_graph(def, &mut read_source, &changed)?;
        }
        flows.push(flow);
    }
    rule_flows(defaults, &mut remaining, &mut flows)?;
    flows.extend(infer(&remaining.0, sources));
    Ok(json!({"format":"flowgen-pr-review-v1","merge":merge,"head":head,"flows":flows}))
}

fn role(path: &str) -> usize {
    static ROLES: LazyLock<Vec<(Regex, usize)>> =
        LazyLock::new(|| {
            [
        (r"(?i)(?:[._-](?:spec|test)\.|/(?:tests?|specs?|__tests__|__snapshots__)/|/test_)", 7),
        (r"(?i)/(?:endpoints?|handlers?|routes?|controllers?|commands?)/", 0),
        (r"(?i)/(?:flows?|services?|jobs?|workers?)/", 1),
        (r"(?i)repositor|firestore|/(?:db|storage|migrations?)/", 3),
        (r"(?i)/(?:locales?|translations?|i18n)/", 6),
        (r"(?i)frontend|/(?:views?|components?|screens?)/|\.tsx$", 5),
        (r"(?i)schema|contract|/(?:types?|models?)/", 2),
        (r"(?i)^/docs/|\.md$", 8),
    ].into_iter().map(|(pattern, role)| (Regex::new(pattern).unwrap(), role)).collect()
        });
    let path = format!("/{path}");
    ROLES
        .iter()
        .find_map(|(pattern, role)| pattern.is_match(&path).then_some(*role))
        .unwrap_or(4)
}

fn area(path: &str) -> &str {
    let mut parts = path.split('/');
    let first = parts.next().unwrap_or_default();
    let Some(second) = parts.next() else {
        return "Repository root";
    };
    if matches!(
        first,
        "pkgs" | "packages" | "apps" | "libs" | "crates" | "src" | "lib"
    ) && parts.next().is_some()
    {
        second
    } else {
        first
    }
}

fn module(path: &str) -> &str {
    static SUFFIX: LazyLock<Regex> = LazyLock::new(|| Regex::new(r"\.[cm]?[jt]sx?$").unwrap());
    SUFFIX.find(path).map_or(path, |m| &path[..m.start()])
}

pub fn is_module(path: &str) -> bool {
    module(path) != path
}

fn target_path(origin: &str, relative: &str) -> String {
    let mut components: Vec<_> = origin.split('/').collect();
    components.pop();
    for part in relative.split('/') {
        match part {
            "" | "." => {}
            ".." if components.last().is_some_and(|p| *p != "..") => {
                components.pop();
            }
            part => components.push(part),
        }
    }
    components.join("/")
}

fn stem(path: &str) -> &str {
    let name = path
        .rsplit('/')
        .next()
        .unwrap_or_default()
        .split('.')
        .next()
        .unwrap_or_default();
    let name = name.strip_prefix("test_").unwrap_or(name);
    name.strip_suffix("_test").unwrap_or(name)
}

fn title_words(stem: &str) -> String {
    static CASE: LazyLock<Regex> = LazyLock::new(|| Regex::new(r"([a-z0-9])([A-Z])").unwrap());
    static DELIM: LazyLock<Regex> = LazyLock::new(|| Regex::new(r"[-_.]+").unwrap());
    let words = CASE.replace_all(stem, "$1 $2");
    DELIM.replace_all(&words, " ").trim().to_owned()
}

fn find(parents: &mut [usize], mut child: usize) -> usize {
    while parents[child] != child {
        parents[child] = parents[parents[child]];
        child = parents[child];
    }
    child
}

fn infer(files: &[&Change], sources: &HashMap<String, String>) -> Vec<Value> {
    static IMPORT: LazyLock<Regex> = LazyLock::new(|| {
        Regex::new(r#"(?:\bfrom\s*|\bimport\s*(?:\(\s*)?|\brequire\s*\(\s*)['"](\.\.?/[^'"]+)['"]"#)
            .unwrap()
    });
    let modules: HashMap<_, _> = files
        .iter()
        .enumerate()
        .flat_map(|(i, file)| {
            [file.path.as_str(), file.old_path.as_str()]
                .into_iter()
                .filter(|p| is_module(p))
                .map(move |p| (module(p), i))
        })
        .collect();
    let mut parents: Vec<_> = (0..files.len()).collect();
    for (i, file) in files.iter().enumerate() {
        let Some(text) = sources.get(&file.path) else {
            continue;
        };
        let mut link = |target: &str| {
            if let Some(&other) = modules.get(target) {
                let left = find(&mut parents, i);
                parents[left] = find(&mut parents, other);
            }
        };
        let name = module(&file.path);
        if let Some(name) = name
            .strip_suffix(".test")
            .or_else(|| name.strip_suffix(".spec"))
        {
            link(name);
        }
        if stem(&file.path) == "index" {
            continue;
        }
        for found in IMPORT.captures_iter(text) {
            let reference = target_path(&file.path, &found[1]);
            let target = module(&reference);
            if target.rsplit('/').next() != Some("index") {
                link(target);
            }
        }
    }
    let mut indices = HashMap::new();
    let mut components = Vec::<Vec<&Change>>::new();
    for (i, &file) in files.iter().enumerate() {
        let root = find(&mut parents, i);
        let index = *indices.entry(root).or_insert_with(|| {
            components.push(Vec::new());
            components.len() - 1
        });
        components[index].push(file);
    }
    let mut flows = Vec::new();
    let mut areas = BTreeMap::<_, Vec<_>>::new();
    for members in components {
        if members.len() > 1 {
            let entry = members
                .iter()
                .find(|f| role(&f.path) == 0)
                .or_else(|| members.iter().find(|f| role(&f.path) != 7))
                .unwrap_or(&members[0]);
            flows.push(component(
                format!("{} · related modules", title_words(stem(&entry.path))),
                &members,
            ));
        } else {
            areas
                .entry(area(&members[0].path))
                .or_default()
                .push(members[0]);
        }
    }
    flows.extend(
        areas
            .into_iter()
            .map(|(name, files)| component(format!("{name} · other changes"), &files)),
    );
    flows
}

fn component(title: String, members: &[&Change]) -> Value {
    let mut steps = BTreeMap::<_, BTreeSet<_>>::new();
    for file in members {
        steps
            .entry(role(&file.path))
            .or_default()
            .insert(file.path.as_str());
    }
    let purposes = [
        "Receive the request",
        "Coordinate the operation",
        "Define the data contract",
        "Read or persist data",
        "Implementation and supporting changes",
        "Present the result",
        "Localize the result",
        "Verify behavior",
        "Document the behavior",
    ];
    let steps: Vec<_> = steps
        .into_iter()
        .map(|(index, files)| json!({"purpose":purposes[index],"files":files}))
        .collect();
    json!({"title":title,"steps":steps})
}
