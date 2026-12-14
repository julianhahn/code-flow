use super::{
    behavior_graph::ordered_nodes, code_preferences, flow_patch::FlowPatch, model::patch_text,
    review_flow::ReviewFlow, review_position::ReviewPosition, session::ReviewSession, PatchText,
};
use crate::{
    backend::{self, Review, ViewKind},
    desktop_update,
    review_sources::{self, Recent},
};
use anyhow::{anyhow, bail, Context, Result};
use serde::{Deserialize, Serialize};
use serde_json::{json, Value};
use std::{
    cell::RefCell,
    collections::HashMap,
    fs,
    io::{self, BufRead, Write},
    sync::{atomic::{AtomicBool, Ordering}, mpsc, Arc},
    time::Instant,
};

#[derive(Clone, Deserialize, Serialize)]
struct Selection {
    #[serde(default)]
    branch: String,
    pr: Option<u64>,
    #[serde(default = "default_base")]
    base: String,
}

fn default_base() -> String {
    "origin/main".into()
}

#[derive(Clone, Copy, PartialEq, Eq)]
enum Item {
    Node { group: usize, node: usize },
    File { file: usize },
}

// Keep declarations and readers together even when they are far apart in
// the diff. Bound the model input independently of the number of files.
fn overview_evidence(review: &Review) -> Value {
    use std::collections::HashSet;
    let field = regex::Regex::new(r"^\s*(?:(?:export|pub|readonly|type|interface|struct|class|enum|const)\s+)*([a-zA-Z_]\w*)\??\s*[:={]").unwrap();
    let mut names = HashSet::new();
    let mut files = Vec::new();
    for file in &review.files {
        let path = file.path.to_lowercase();
        let contract = [
            "type",
            "schema",
            "dto",
            "model",
            "contract",
            "migration",
            ".proto",
        ]
        .iter()
        .any(|key| path.contains(key));
        let test = path.contains("test") || path.contains("spec.");
        let mut coordinates = super::flow_patch::HunkCoordinates::default();
        let mut lines = Vec::new();
        for row in file.patch.lines() {
            let Some((old, line)) = coordinates.advance(row).last() else {
                continue;
            };
            let text = row[1..].trim();
            if text.is_empty() {
                continue;
            }
            let changed = !row.starts_with(' ');
            let declaration = changed
                && !test
                && (contract
                    || ["interface ", "type ", "struct ", "class ", "enum "]
                        .iter()
                        .any(|k| text.contains(k)));
            if declaration {
                if let Some(cap) = field.captures(text) {
                    names.insert(cap[1].to_owned());
                }
            }
            lines.push((line, old, changed, declaration, text));
        }
        files.push((&file.path, test, lines));
    }
    let mut ranked = Vec::new();
    for (i, (_, test, lines)) in files.iter().enumerate() {
        let mut counts = [0; 5];
        for (j, &(_, _, changed, declaration, text)) in lines.iter().enumerate() {
            let rank = if *test {
                4
            } else if declaration {
                0
            } else if text
                .split(|c: char| !c.is_alphanumeric() && c != '_')
                .any(|id| names.contains(id))
            {
                1
            } else if changed {
                2
            } else {
                3
            };
            if counts[rank] < 120 {
                ranked.push((rank, counts[rank], i, j));
                counts[rank] += 1;
            }
        }
    }
    ranked.sort_unstable();
    let mut remaining = 72000usize;
    let mut selected = std::collections::BTreeMap::<usize, Vec<usize>>::new();
    for (_, _, i, j) in ranked {
        let cost = files[i].2[j].4.len().min(500)
            + 12
            + if selected.contains_key(&i) {
                0
            } else {
                files[i].0.len()
            };
        if cost > remaining {
            break;
        }
        remaining -= cost;
        selected.entry(i).or_default().push(j);
    }
    Value::Array(
        selected
            .into_iter()
            .map(|(i, mut ids)| {
                ids.sort_unstable();
                let lines: Vec<_> = ids
                    .into_iter()
                    .map(|j| {
                        let (n, old, changed, _, text) = files[i].2[j];
                        let sign = if old {
                            "-"
                        } else if changed {
                            "+"
                        } else {
                            " "
                        };
                        format!("{sign}{n} {}", text.chars().take(500).collect::<String>())
                    })
                    .collect();
                json!({"file":files[i].0, "lines":lines})
            })
            .collect(),
    )
}

struct NativePatch {
    diff: FlowPatch,
    context: Vec<Value>,
    anchors: HashMap<(usize, usize), usize>,
}

impl NativePatch {
    fn build(review: &Review, flow: &ReviewFlow, group: usize) -> Self {
        use std::collections::{BTreeMap, BTreeSet};

        let mut diff = FlowPatch::build(&review.files, flow, group);
        let mut context = Vec::new();
        let mut anchors = HashMap::new();
        let mut missing = BTreeMap::<_, BTreeMap<usize, Vec<_>>>::new();
        for graph in flow.graphs[group].iter() {
            for (node_id, node) in graph.nodes.iter().enumerate() {
                let file = flow.box_reviews[group][node_id].file;
                for (step, anchor) in node.anchors.iter().enumerate() {
                    let old = anchor.side == "base";
                    if file.is_some_and(|f| diff.source_lines.contains_key(&(f, old, anchor.line)))
                    {
                        continue;
                    }
                    let path = match file {
                        Some(f) if old => &review.files[f].old_path,
                        Some(f) => &review.files[f].path,
                        None => &node.file,
                    };
                    let oid = if old { &review.merge } else { &review.head };
                    let key = (format!("{oid}:{path}"), old, node.file.as_str());
                    missing
                        .entry(key)
                        .or_default()
                        .entry(anchor.line)
                        .or_default()
                        .push((node_id, step));
                }
            }
        }
        // Batch pinned reads once per flow. Append excerpts so the existing diff
        // row offsets, syntax spans and approval evidence remain unchanged.
        let specs: BTreeSet<_> = missing.keys().map(|(spec, _, _)| spec.clone()).collect();
        let sources = backend::pinned_sources::load(specs).unwrap_or_default();
        let offset = diff.content.lines().count();
        for ((spec, old, path), wanted) in missing {
            let Some(source) = sources.get(&spec) else {
                continue;
            };
            let lines: Vec<_> = source.lines().collect();
            let side = if old { "Base" } else { "Head" };
            let mut end = 0;
            let language = super::diff_syntax::Language::from_path(path);
            let mut excerpt = super::diff_syntax::Hunk::default();
            for (&number, steps) in &wanted {
                if number == 0 || number > lines.len() {
                    continue;
                }
                let start = (number - 1).saturating_sub(12);
                if end == 0 || start > end {
                    std::mem::take(&mut excerpt).paint(None, language, &mut diff.syntax);
                    context.push(json!({"text": format!("{path} · {side} source"), "file": path, "kind": "heading"}));
                    end = start;
                }
                let next = (number + 12).min(lines.len());
                for (i, text) in lines[end..next].iter().enumerate() {
                    let text = crate::widgets::display_text(text);
                    excerpt.push((offset + context.len()) as i32, &format!(" {text}"));
                    context.push(json!({"file": path, "number": end + i + 1, "sign": " ",
                        "text": text, "kind": "context",
                        "side": if old { "base" } else { "head" }}));
                }
                end = next;
                for &id in steps {
                    anchors.insert(id, offset + context.len() - (end - number) - 1);
                }
            }
            excerpt.paint(None, language, &mut diff.syntax);
        }
        Self {
            diff,
            context,
            anchors,
        }
    }
}

struct Board {
    opened: Instant,
    selection: Selection,
    review: Review,
    pr_metadata: Option<Value>,
    review_plan: Option<Vec<Value>>,
    group_order: Vec<usize>,
    flow: Option<ReviewFlow>,
    view_id: String,
    session: ReviewSession,
    patches: Vec<PatchText>,
    items: Vec<Item>,
    selected: usize,
    active_flow: Option<usize>,
    evidence_focus: bool,
    step: usize,
    hide_specs: bool,
    search_query: String,
    search_hides_specs: bool,
    search_matches: Vec<(usize, code_flow_core::review::DiffMatch)>,
    search_index: usize,
    draft: Option<backend::review_edit::Draft>,
    flow_patches: RefCell<HashMap<usize, NativePatch>>,
}

impl Board {
    fn open(selection: Selection, cancel: Arc<AtomicBool>) -> Result<(Self, Option<backend::review_report::Report>)> {
        let root = backend::review_root();
        if !root.is_dir() {
            anyhow::bail!(
                "Review checkout not found at {}. Set CODE_FLOW_REVIEW_ROOT to a separate clone of {}.",
                root.display(),
                backend::repo_name()
            );
        }

        let pr = if let Some(number) = selection.pr {
            backend::overview(&root, "", Some(&number.to_string())).map_err(anyhow::Error::msg)?
        } else {
            backend::branches(&root, true).map_err(anyhow::Error::msg)?;
            None
        };
        let (review, saved) = backend::resume_review(
            &root,
            &selection.branch,
            &selection.base,
            pr.as_ref(),
            &cancel,
        )
        .map_err(anyhow::Error::msg)?
        .map_or_else(
            || {
                backend::build(
                    &root,
                    &selection.branch,
                    &selection.base,
                    pr.as_ref(),
                    &cancel,
                    |_, _, _| {},
                )
                .map(|review| (review, None))
                .map_err(anyhow::Error::msg)
            },
            Ok,
        )?;
        let bundle = match saved
            .or_else(|| backend::saved_bundle(&review, ViewKind::Diagrams).flatten())
            .or_else(|| backend::saved_bundle(&review, ViewKind::Flows).flatten())
            .filter(|b| !backend::authored::legacy_long_plan(b))
        {
            Some(bundle) => Some(bundle),
            None if review.files.is_empty() => None,
            None => {
                let bundle =
                    backend::generate_flows(&root, &review.merge, &review.head, Some(&cancel))
                        .map_err(anyhow::Error::msg)?;
                backend::save_review_view(&review, ViewKind::Flows, Some(&bundle));
                Some(bundle)
            }
        };
        let report = pr.as_ref().zip(bundle.as_deref()).and_then(|(pr, bytes)| {
            backend::review_report::restore(pr, bytes).unwrap_or_else(|error| {
                eprintln!("Could not restore saved review: {error}");
                None
            })
        });
        Ok((Self::from_review(selection, review, pr, bundle.as_deref())?, report))
    }

    fn remember(&self) -> io::Result<()> {
        let entry = if let Some(pr) = self.selection.pr {
            Recent {
                mode: "pr".into(),
                value: pr.to_string(),
                title: self
                    .pr_metadata
                    .as_ref()
                    .and_then(|metadata| metadata["title"].as_str())
                    .map_or_else(|| format!("Pull request #{pr}"), str::to_owned),
                base: None,
            }
        } else {
            Recent {
                mode: "branch".into(),
                value: self.selection.branch.clone(),
                title: self.selection.branch.clone(),
                base: Some(self.selection.base.clone()),
            }
        };
        review_sources::remember_recent(&backend::state_dir(), entry)
    }

    fn from_review(
        selection: Selection,
        review: Review,
        pr: Option<Value>,
        bundle: Option<&[u8]>,
    ) -> Result<Self> {
        use sha2::{Digest, Sha256};
        let view_id =
            bundle.map_or_else(String::new, |bytes| format!("{:x}", Sha256::digest(bytes)));
        let paths = review
            .files
            .iter()
            .enumerate()
            .map(|(i, file)| (file.path.clone(), i))
            .collect();
        let patches: Vec<_> = review
            .files
            .iter()
            .map(|file| patch_text(&file.patch))
            .collect();
        let flow = bundle
            .map(|bytes| {
                ReviewFlow::load(
                    bytes,
                    &review.merge,
                    &review.head,
                    &paths,
                    &review.files,
                    &patches,
                )
            })
            .transpose()
            .map_err(anyhow::Error::msg)?;
        let session = ReviewSession::open(
            &review.scope,
            &review.merge,
            &review.head,
            flow.as_ref(),
            &review.files,
            &patches,
        )
        .map_err(anyhow::Error::msg)?;
        let review_plan = bundle.and_then(|bytes| {
            #[derive(serde::Deserialize)]
            struct Metadata {
                review_plan: Option<Vec<Value>>,
            }
            serde_json::from_slice::<Metadata>(bytes).ok()?.review_plan
        });
        // A retry can append an earlier diagram. Preserve the stored IDs used
        // by findings, approvals and previews, and order only the traversal.
        let mut items = Vec::new();
        let mut group_order = Vec::new();
        if let Some(flow) = &flow {
            group_order.extend(0..flow.graphs.len());
            if let Some(plan) = &review_plan {
                let ranks: HashMap<_, _> = plan.iter().enumerate()
                    .filter_map(|(i, entry)| Some((entry["title"].as_str()?, i)))
                    .collect();
                group_order.sort_by_key(|&group| {
                    ranks.get(flow.titles[group].as_str()).copied().unwrap_or(usize::MAX)
                });
            }
            for &group in &group_order {
                if let Some(graph) = &flow.graphs[group] {
                    items.extend(
                        ordered_nodes(graph)
                            .into_iter()
                            .map(|node| Item::Node { group, node }),
                    );
                }
            }
        }
        items.extend((0..review.files.len()).map(|file| Item::File { file }));
        let position = ReviewPosition::path(&review.scope, &review.merge, &review.head);
        let (selected, step) = flow
            .as_ref()
            .and_then(|flow| {
                let (group, node, step) = ReviewPosition::load(&position)?.locate(flow)?;
                let index = items
                    .iter()
                    .position(|&item| item == (Item::Node { group, node }))?;
                Some((index, step))
            })
            .unwrap_or_default();
        let last = backend::state_dir().join("last-review.json");
        fs::create_dir_all(last.parent().unwrap())?;
        let mut pending = tempfile::NamedTempFile::new_in(last.parent().unwrap())?;
        serde_json::to_writer(&mut pending, &selection)?;
        pending.persist(last)?;
        let active_flow = match items.get(selected) {
            Some(Item::Node { group, .. }) => Some(*group),
            _ => None,
        };
        Ok(Self {
            selection,
            review,
            opened: Instant::now(),
            pr_metadata: pr,
            review_plan,
            group_order,
            flow,
            view_id,
            session,
            patches,
            items,
            selected,
            active_flow,
            evidence_focus: false,
            step,
            hide_specs: false,
            search_query: String::new(),
            search_hides_specs: false,
            search_matches: Vec::new(),
            search_index: 0,
            draft: None,
            flow_patches: RefCell::new(HashMap::new()),
        })
    }

    fn set_position(&mut self, selected: usize, step: usize) {
        self.selected = selected;
        self.evidence_focus = false;
        self.step = step;
        if let (Some(Item::Node { group, node }), Some(flow)) =
            (self.items.get(selected), &self.flow)
        {
            self.active_flow = Some(*group);
            let graph = flow.graphs[*group].as_ref().unwrap();
            let position =
                ReviewPosition::path(&self.review.scope, &self.review.merge, &self.review.head);
            if let Err(error) = ReviewPosition::save(
                &position,
                &flow.titles[*group],
                &graph.nodes[*node].id,
                step,
            ) {
                eprintln!("Could not save review position: {error}");
            }
        }
    }

    fn metadata(&self, item: Item) -> Value {
        match item {
            Item::Node { group, node } => {
                let flow = self.flow.as_ref().unwrap();
                let card = &flow.graphs[group].as_ref().unwrap().nodes[node];
                let review = &flow.box_reviews[group][node];
                let key = &review.key;
                let locations: Vec<_> = card
                    .anchors
                    .iter()
                    .map(|anchor| {
                        let old = anchor.side == "base";
                        let change = review.file.and_then(|file| {
                            let patch = &self.patches[file];
                            review
                                .rows
                                .iter()
                                .find(|&&row| patch.source_line(row, old) == Some(anchor.line))
                        });
                        json!({"line": anchor.line, "kind": anchor.kind, "side": anchor.side,
                        "changed": change.is_some()})
                    })
                    .collect();
                json!({"title": card.title, "path": card.file, "summary": card.summary,
                    "flow": flow.titles[group], "group": group, "node": node,
                    "locations": locations, "depth": card.depth, "column": card.sequence,
                    "steps": card.anchors.iter().map(|anchor| anchor.show.as_str()).collect::<Vec<_>>(),
                    "approved": self.session.approved_boxes.borrow().contains(key), "kind": "box"})
            }
            Item::File { file } => {
                let path = &self.review.files[file].path;
                json!({"title": path.rsplit('/').next().unwrap_or(path), "path": path,
                    "flow": "Changed files", "kind": "file",
                    "approved": self.session.viewed.borrow().contains(&file)})
            }
        }
    }

    fn folder_order(&self) -> Vec<(usize, usize)> {
        code_flow_core::review::folder_order(&self.review.files, self.hide_specs)
    }

    fn folder_map(&self, request: &Value) -> Value {
        if self.active_flow.is_some() {
            return Value::Null;
        }
        let order = self.folder_order();
        let file_start = self.items.len() - self.review.files.len();
        let key = format!(
            "{}:{}:{}:{file_start}:{}",
            self.review.scope, self.review.head, self.review.merge, self.hide_specs
        );
        let mut map = json!({
            "key": key, "hide_specs": self.hide_specs, "visible": order.len(),
            "viewed": order.iter().filter(|(_, file)| self.session.viewed.borrow().contains(file)).count(),
        });
        if request["known_folder"] == key {
            return map;
        }
        map["files"] = json!(order.into_iter().map(|(column, file)| {
            let patch = &self.patches[file];
            let preview = patch.content[patch.preview.bytes.clone()].lines().enumerate().map(|(row, text)| {
                let row = patch.preview.first_line as usize + row;
                let old = patch.source_line(row, true);
                let new = patch.source_line(row, false);
                let digits = |number: Option<usize>| number.map_or(0, |line| line.to_string().len()).max(5);
                let sign = match (old, new) {
                    (None, Some(_)) => "+",
                    (Some(_), None) => "-",
                    _ => " ",
                };
                let source = if old.is_some() || new.is_some() {
                    text.get(digits(old) + digits(new) + 4..).unwrap_or(text)
                } else {
                    text
                };
                format!("{sign} {source}").chars().take(240).collect::<String>()
            }).collect::<Vec<_>>();
            json!({"index": file_start + file,
                "column": code_flow_core::review::COLUMNS[column], "status": self.review.files[file].status,
                "rows": preview})
        }).collect::<Vec<_>>());
        map
    }

    fn evidence(&self) -> impl Iterator<Item = &super::flow_changes::FileChanges> {
        self.active_flow
            .and_then(|group| self.flow.as_ref()?.changes.groups.get(group))
            .into_iter()
            .flat_map(|group| &group.files)
            .filter(|entry| !entry.evidence.is_empty())
    }

    fn evidence_approved(&self, file: usize, rows: &[usize]) -> bool {
        !rows.is_empty()
            && rows
                .iter()
                .all(|row| self.session.approved.borrow()[file].contains(row))
    }

    fn evidence_cards(&self) -> Vec<Value> {
        let start = self.items.len() - self.review.files.len();
        self.evidence()
            .map(|entry| {
                let file = &self.review.files[entry.file];
                let rows = entry.evidence_review_rows(&self.patches[entry.file]);
                let preview = entry
                    .evidence
                    .iter()
                    .flat_map(|hunk| {
                        std::iter::once(hunk.caption.as_str()).chain(
                            hunk.rows
                                .iter()
                                .flat_map(|range| file.patch[range.clone()].lines()),
                        )
                    })
                    .take(7)
                    .map(|row| {
                        crate::widgets::display_text(row)
                            .chars()
                            .take(240)
                            .collect::<String>()
                    })
                    .collect::<Vec<_>>();
                json!({"index": start + entry.file, "path": file.path, "rows": preview,
                "changed": rows.len(), "approved": self.evidence_approved(entry.file, &rows)})
            })
            .collect()
    }

    fn update_evidence(&mut self, request: &Value) -> Result<Value> {
        let indices = request["indices"]
            .as_array()
            .context("Select evidence to approve.")?;
        let mut planned = Vec::new();
        for index in indices {
            let index = index.as_u64().context("Invalid evidence selection.")? as usize;
            let Some(Item::File { file }) = self.items.get(index) else {
                bail!("Invalid evidence selection.")
            };
            let entry = self
                .evidence()
                .find(|entry| entry.file == *file)
                .context("This evidence belongs to another flow.")?;
            let rows = entry.evidence_review_rows(&self.patches[*file]);
            let value = request["value"]
                .as_bool()
                .unwrap_or_else(|| !self.evidence_approved(*file, &rows));
            planned.push((index, *file, rows, value));
        }
        // A batch has no single destination. Only move after a successful single approval.
        let advance = match planned.as_slice() {
            [(index, _, _, true)] if request["stay"] != true => Some(*index),
            _ => None,
        };
        for (_, file, rows, value) in planned {
            self.session.set_rows(
                file,
                &self.review.files[file],
                self.patches[file].review_rows(),
                &rows,
                value,
            )?;
        }
        if let Some(index) = advance {
            self.set_position(index, 0);
            self.evidence_focus = true;
            self.navigate(1, "box");
        }
        Ok(self.snapshot(request))
    }

    fn evidence_anchor(&self, file: usize) -> Option<(usize, bool)> {
        if !self.evidence_focus {
            return None;
        }
        let patch = &self.patches[file];
        let entry = self.evidence().find(|entry| entry.file == file)?;
        for row in entry.evidence_review_rows(patch) {
            for old in [false, true] {
                if let Some(line) = patch.source_line(row, old) {
                    return Some((line, old));
                }
            }
        }
        None
    }

    fn focus(
        &self,
    ) -> (
        String,
        Option<usize>,
        Option<usize>,
        bool,
        Vec<String>,
        Value,
    ) {
        match self.items.get(self.selected).copied() {
            Some(Item::Node { group, node }) => {
                let flow = self.flow.as_ref().unwrap();
                let graph = flow.graphs[group].as_ref().unwrap();
                let card = &graph.nodes[node];
                let anchor = card.anchors.get(self.step);
                let old = anchor.is_some_and(|step| step.side == "base");
                let line = anchor.map(|step| step.line);
                let file = flow.box_reviews[group][node].file;
                let steps = card.anchors.iter().map(|step| step.show.clone()).collect();
                let context = json!({"title": flow.titles[group], "description": flow.descriptions[group],
                    "focused_box": {"id": card.id, "title": card.title, "summary": card.summary,
                    "step": anchor}, "diagram": {"nodes": graph.nodes, "edges": graph.edges}});
                (card.file.clone(), file, line, old, steps, context)
            }
            Some(Item::File { file }) => {
                let anchor = self.evidence_anchor(file);
                (
                    self.review.files[file].path.clone(),
                    Some(file),
                    anchor.map(|(line, _)| line),
                    anchor.is_some_and(|(_, old)| old),
                    vec![],
                    Value::Null,
                )
            }
            None => (String::new(), None, None, false, vec![], Value::Null),
        }
    }

    fn diff_rows(&self, file: Option<usize>) -> (Vec<Value>, Vec<Value>) {
        use super::diff_syntax::{Hunk, Language};
        let Some(file) = file else {
            return (Vec::new(), Vec::new());
        };
        let paths = &self.review.files[file];
        let base = Language::from_path(&paths.old_path);
        let head = Language::from_path(&paths.path);
        let patch = &self.patches[file];
        let mut spans = Vec::new();
        let mut source = Hunk::default();
        let mut section_start = 0;
        let mut gutters = Vec::new();
        let mut code = Vec::new();
        for (row, line) in patch.content.lines().enumerate() {
            let section = patch.section_rows(row).start;
            if section != section_start {
                std::mem::take(&mut source).paint(base, head, &mut spans);
                section_start = section;
            }
            let old = patch.source_line(row, true);
            let new = patch.source_line(row, false);
            let digits = |number: Option<usize>| number.map_or(0, |n| n.to_string().len()).max(5);
            let gutter = if old.is_some() || new.is_some() {
                digits(old) + digits(new) + 3
            } else {
                0
            };
            let raw = line.get(gutter..).unwrap_or(line);
            if gutter != 0 && (base.is_some() || head.is_some()) {
                source.push(row as i32, raw);
            }
            gutters.push(gutter as i32);
            let (sign, kind) = match (old, new) {
                (Some(_), None) => ("−", "deleted"),
                (None, Some(_)) => ("+", "inserted"),
                _ => (" ", "context"),
            };
            code.push(json!({"number": new.or(old), "sign": sign, "kind": kind,
                "text": if gutter == 0 { raw } else { raw.get(1..).unwrap_or(raw) }}));
        }
        source.paint(base, head, &mut spans);
        let syntax = spans
            .into_iter()
            .map(|span| {
                let (kind, row, start, end) = span.parts();
                let gutter = gutters[row as usize];
                json!([kind, row, start + gutter, end + gutter, start - 1, end - 1])
            })
            .collect();
        (code, syntax)
    }

    fn connections(&self) -> Vec<Value> {
        let Some(flow) = &self.flow else {
            return Vec::new();
        };
        let mut ids = std::collections::HashMap::new();
        for (index, item) in self.items.iter().enumerate() {
            if let Item::Node { group, node } = item {
                let graph = flow.graphs[*group].as_ref().unwrap();
                ids.insert((*group, graph.nodes[*node].id.as_str()), index);
            }
        }
        flow.graphs
            .iter()
            .enumerate()
            .flat_map(|(group, graph)| {
                graph.iter().flat_map(|graph| &graph.edges).filter_map({
                    let ids = &ids;
                    move |edge| {
                        Some(json!({
                            "from": ids.get(&(group, edge.from.as_str()))?,
                            "to": ids.get(&(group, edge.to.as_str()))?,
                            "kind": edge.kind, "label": edge.label, "anchor": edge.from_anchor,
                        }))
                    }
                })
            })
            .collect()
    }

    fn flow_diff(
        &self,
        request: &Value,
        file: Option<usize>,
        line: Option<usize>,
        old: bool,
    ) -> Value {
        if request["flow_diff"] != true {
            return Value::Null;
        }
        let (Some(group), Some(flow)) = (self.active_flow, &self.flow) else {
            return Value::Null;
        };
        let mut patches = self.flow_patches.borrow_mut();
        // Each entry now includes the full comparison. Bound it to the active order.
        patches.retain(|&id, _| id == group);
        let native = patches.entry(group).or_insert_with(|| NativePatch::build(&self.review, flow, group));
        let patch = &native.diff;
        let key = format!(
            "{}:{}:{}:{group}",
            self.review.merge, self.review.head, self.view_id
        );
        let excerpt = match self.items.get(self.selected) {
            Some(Item::Node { node, .. }) => native.anchors.get(&(*node, self.step)).copied(),
            _ => None,
        };
        let row = excerpt.or_else(|| {
            let file = file?;
            let at = match line {
                Some(n) => patch.source_lines.get(&(file, old, n)),
                None => patch.file_lines.get(&file),
            };
            at.map(|&r| r as usize)
        });
        let mut result = json!({"key": key, "row": row, "source_context": excerpt.is_some()});
        if request["known_flow"] == key {
            return result;
        }
        let mut kinds = patch.spans.iter().peekable();
        let headings: HashMap<_, _> = patch
            .file_lines
            .iter()
            .map(|(&file, &index)| (index, self.review.files[file].path.as_str()))
            .collect();
        let mut current_file = None;
        let mut numbers = HashMap::new();
        for (&(_, base, number), &index) in &patch.source_lines {
            if base {
                numbers.entry(index).or_insert(number);
            } else {
                numbers.insert(index, number);
            }
        }
        let code: Vec<_> = patch.content.lines().enumerate().map(|(index, text)| {
            let at = index as i32;
            if let Some(path) = headings.get(&at) {
                current_file = Some(*path);
            }
            while kinds.peek().is_some_and(|span| span.2 <= at) {
                kinds.next();
            }
            let kind = kinds.peek().and_then(|span| (span.1 <= at).then_some(span.0)).unwrap_or("");
            let number = numbers.get(&at);
            let strip = number.is_some() && text.starts_with(['+', '-', ' ']);
            json!({
                "text": if strip { &text[1..] } else { text }, "file": current_file,
                "number": number,
                "sign": match kind { "add" => "+", "del" => "−", _ => " " },
                "kind": match kind { "add" => "inserted", "del" => "deleted",
                    "file-heading" => "heading", _ => if strip { "context" } else { "metadata" } }
            })
        }).collect();
        let syntax: Vec<_> = patch
            .syntax
            .iter()
            .filter_map(|span| {
                let (kind, row, start, end) = span.parts();
                (start >= 1).then(|| json!([kind, row, start, end, start - 1, end - 1]))
            })
            .collect();
        result["rows"] = Value::Array(code.into_iter().chain(native.context.iter().cloned()).collect());
        result["syntax"] = Value::Array(syntax);
        result
    }

    fn snapshot(&self, request: &Value) -> Value {
        let (path, file, line, old, steps, _) = self.focus();
        let patch = file.map(|file| &self.patches[file]);
        let row = line.and_then(|line| patch?.source_row(line, old).map(|(row, _)| row));
        let content = patch
            .map(|patch| patch.content.as_str())
            .unwrap_or_default();
        let approved = self
            .items
            .iter()
            .filter(|&&item| {
                if let Item::Node { group, node } = item {
                    let key = &self.flow.as_ref().unwrap().box_reviews[group][node].key;
                    self.session.approved_boxes.borrow().contains(key)
                } else {
                    false
                }
            })
            .count();
        let boxes = self
            .items
            .iter()
            .filter(|item| matches!(item, Item::Node { .. }))
            .count();
        let (code, syntax) = self.diff_rows(file);
        let routes = self.connections();
        let counts = |old| patch.map_or(0, |patch| patch.edited_lines(old).count());
        let overview = self.pr_metadata.as_ref().map(|pr| {
            let (state, decision) = backend::pull_request_status(pr);
            let flows = self.flow.as_ref().map(|plan| {
                plan.titles.iter().enumerate().filter_map(|(i, title)| {
                    let description = plan.descriptions.get(i).and_then(Option::as_deref);
                    let ready = plan.graphs.get(i).is_some_and(Option::is_some);
                    (ready || description.is_some()).then(|| json!({
                        "title": title, "description": description, "ready": ready,
                    }))
                }).collect::<Vec<_>>()
            }).unwrap_or_default();
            json!({
                "title": pr["title"], "state": state, "decision": decision,
                "source": pr["headRefName"], "target": pr["baseRefName"],
                "purpose": backend::purpose_excerpt(pr["body"].as_str().unwrap_or_default()),
                "flows": self.review_plan.as_ref().unwrap_or(&flows),
                "checks": backend::checks_summary(&pr["statusCheckRollup"]),
                "files": pr["changedFiles"], "additions": pr["additions"], "deletions": pr["deletions"],
            })
        });
        json!({
            "pr": self.selection.pr, "branch": self.selection.branch, "base": self.selection.base,
            "code_font_size": code_preferences::font_size(&backend::state_dir()),
            "light_mode": fs::read_to_string(backend::state_dir().join("appearance"))
                .map_or(true, |appearance| appearance.trim() == "light"),
            "head": self.review.head, "base_oid": self.review.base, "merge": self.review.merge, "repo": backend::repo_name(), "items": self.items.iter().map(|&item| self.metadata(item)).collect::<Vec<_>>(),
            "selected": self.selected, "step": self.step, "steps": steps, "path": path,
            "focused_line":line.map(|n| json!({"line":n,"side":if old { "base" } else { "head" }})),
            "editor_target": (!path.is_empty() && file.is_none_or(|file| !self.review.files[file].status.starts_with('D')))
                .then(|| json!({"path": path, "line": line.filter(|_| !old)})),
            "reference_summary": (!path.is_empty()).then(|| code_flow_core::review::reference_summary(&path)),
            "active_flow": self.active_flow, "evidence_focus": self.evidence_focus, "view_id": self.view_id,
            "active_flow_title": self.active_flow.and_then(|group| self.flow.as_ref()?.titles.get(group)),
            "active_flow_description": self.active_flow.and_then(|group| self.flow.as_ref()?.descriptions.get(group)),
            "folder_map": self.folder_map(request),
            "evidence": self.evidence_cards(),
            "flow_stats": self.active_flow.and_then(|group| {
                let flow = self.flow.as_ref()?;
                let reviews = &flow.box_reviews[group];
                let approved = self.session.approved_boxes.borrow();
                let changes = &flow.changes.groups[group];
                Some(json!({
                    "boxes": reviews.len(), "approved": reviews.iter().filter(|item| approved.contains(&item.key)).count(),
                    "files": changes.files.len(), "additions": changes.additions, "deletions": changes.deletions,
                    "covered": changes.files.iter().map(|file| file.direct_lines).sum::<usize>(),
                }))
            }),
            "overview": overview,
            "additions": counts(false), "deletions": counts(true),
            "flow_diff": self.flow_diff(request, file, line, old), "diff": content, "row": row, "code_rows": code, "syntax": syntax,
            "connections": routes.iter().map(|edge| [&edge["from"], &edge["to"]]).collect::<Vec<_>>(),
            "routes": routes, "boxes": boxes, "approved": approved
        })
    }

    fn navigate(&mut self, direction: i64, unit: &str) {
        let backward = direction < 0;
        if self.active_flow.is_none() {
            use code_flow_core::review::{folder_destination, FolderMove};
            let movement = match unit {
                "box" => FolderMove::Horizontal,
                "step" => FolderMove::Vertical,
                "unviewed" => FolderMove::NextUnviewed,
                _ => return,
            };
            let Some(Item::File { file }) = self.items.get(self.selected) else { return };
            let next = folder_destination(&self.folder_order(), *file, movement, backward, |id| {
                self.session.viewed.borrow().contains(&id)
            });
            if let Some(file) = next {
                self.set_position(self.items.len() - self.review.files.len() + file, 0);
            }
            return;
        }
        if unit == "step" {
            let count = self.step_count(self.selected);
            if backward && self.step > 0 {
                self.set_position(self.selected, self.step - 1);
                return;
            }
            if !backward && self.step + 1 < count {
                self.set_position(self.selected, self.step + 1);
                return;
            }
        }
        let mut stops = Vec::new();
        if let (Some(_), Some(flow)) = (self.active_flow, &self.flow) {
            let file_start = self.items.len() - self.review.files.len();
            for &group in &self.group_order {
                let graph = &flow.graphs[group];
                stops.extend(self.items.iter().enumerate().filter_map(
                    |(index, item)| match item {
                        Item::Node {
                            group: candidate, ..
                        } if *candidate == group => Some((Some(group), index, false)),
                        _ => None,
                    },
                ));
                if unit != "flow" || graph.is_none() {
                    let cards: Vec<_> = flow.changes.groups[group]
                        .files
                        .iter()
                        .filter(|entry| !entry.evidence.is_empty()
                            && (!self.hide_specs || !super::is_spec(&self.review.files[entry.file].path)))
                        .collect();
                    stops.extend([0, 1].into_iter().flat_map(|column| {
                        cards
                            .iter()
                            .skip(column)
                            .step_by(2)
                            .map(move |entry| (Some(group), file_start + entry.file, true))
                    }));
                }
            }
        }
        let current = if unit == "flow" {
            stops
                .iter()
                .position(|(group, _, _)| *group == self.active_flow)
        } else {
            stops
                .iter()
                .position(|entry| *entry == (self.active_flow, self.selected, self.evidence_focus))
        };
        let Some(current) = current else { return };
        let next = if backward {
            stops
                .iter()
                .take(current)
                .rposition(|(group, ..)| unit != "flow" || *group != self.active_flow)
        } else {
            stops
                .iter()
                .enumerate()
                .skip(current + 1)
                .find_map(|(index, (group, ..))| {
                    (unit != "flow" || *group != self.active_flow).then_some(index)
                })
        };
        let Some(next) = next else { return };
        let group = stops[next].0;
        let (_, index, evidence) = if unit == "flow" {
            *stops.iter().find(|(candidate, ..)| *candidate == group).unwrap()
        } else {
            stops[next]
        };
        let step = if backward && unit == "step" {
            self.step_count(index).saturating_sub(1)
        } else {
            0
        };
        self.set_position(index, step);
        self.active_flow = group;
        self.evidence_focus = evidence;
    }

    fn step_count(&self, selected: usize) -> usize {
        match (self.items.get(selected), &self.flow) {
            (Some(Item::Node { group, node }), Some(flow)) => {
                flow.graphs[*group].as_ref().unwrap().nodes[*node]
                    .anchors
                    .len()
            }
            _ => 0,
        }
    }

    fn change(&mut self, request: &Value) -> Result<Value> {
        if request["op"] == "folders" {
            if let Some(hide) = request["hide_specs"].as_bool() {
                self.hide_specs = hide;
            }
            self.active_flow = None;
            self.evidence_focus = false;
            let file_start = self.items.len() - self.review.files.len();
            let order = self.folder_order();
            if !order
                .iter()
                .any(|&(_, file)| file_start + file == self.selected)
            {
                self.set_position(
                    order
                        .first()
                        .map_or(self.items.len(), |&(_, file)| file_start + file),
                    0,
                );
            }
            return Ok(self.snapshot(request));
        }
        if request["op"] == "navigate" {
            self.navigate(
                request["direction"].as_i64().unwrap_or(1),
                request["unit"].as_str().unwrap_or("box"),
            );
            return Ok(self.snapshot(request));
        }
        if request["op"] == "evidence-approve" {
            return self.update_evidence(request);
        }
        let selected = if request["op"] == "select"
            || request["op"] == "approve" && request["index"].is_u64()
        {
            request["index"]
                .as_u64()
                .context("Missing review item index.")? as usize
        } else {
            self.selected
        };
        let item = *self
            .items
            .get(selected)
            .context("No review item is selected.")?;
        match request["op"].as_str().unwrap_or_default() {
            "select" => {
                let step = request["step"].as_u64().unwrap_or_default() as usize;
                let step = match item {
                    Item::Node { group, node }
                        if step
                            < self.flow.as_ref().unwrap().graphs[group]
                                .as_ref()
                                .unwrap()
                                .nodes[node]
                                .anchors
                                .len() =>
                    {
                        step
                    }
                    _ => 0,
                };
                self.set_position(selected, step);
                self.evidence_focus = request["evidence"] == true
                    && matches!(item, Item::File {file} if self.evidence().any(|entry| entry.file == file));
                if matches!(item, Item::File { .. }) && !self.evidence_focus {
                    self.active_flow = None;
                    if let Item::File { file } = item {
                        if super::is_spec(&self.review.files[file].path) {
                            self.hide_specs = false;
                        }
                    }
                }
            }
            "step" => {
                let (_, _, _, _, steps, _) = self.focus();
                let step = request["index"].as_u64().context("Missing step index.")? as usize;
                if step < steps.len() {
                    self.set_position(self.selected, step);
                }
            }
            "approve" => {
                let value = request["value"].as_bool().unwrap_or(true);
                match item {
                    Item::Node { group, node } => {
                        let entry = &self.flow.as_ref().unwrap().box_reviews[group][node];
                        self.session
                            .set_box(entry, &self.review.files, &self.patches, value)?;
                    }
                    Item::File { file } => {
                        self.session.set_file(
                            file,
                            &self.review.files[file],
                            self.patches[file].review_rows(),
                            value,
                        )?;
                    }
                }
                if request["stay"] != true {
                    if self.selected != selected {
                        self.set_position(selected, 0);
                    }
                    if value {
                        let unit = if self.active_flow.is_none() { "unviewed" } else { "box" };
                        self.navigate(1, unit);
                    }
                }
            }
            _ => bail!("Unknown review action."),
        }
        Ok(self.snapshot(request))
    }

    fn search(&mut self, request: &Value) -> Value {
        let query: String = request["query"]
            .as_str()
            .unwrap_or_default()
            .chars()
            .take(512)
            .collect();
        if query != self.search_query || self.search_hides_specs != self.hide_specs {
            self.search_query = query;
            self.search_hides_specs = self.hide_specs;
            self.search_index = 0;
            self.search_matches.clear();
            if let Some(pattern) = code_flow_core::review::diff_search(&self.search_query) {
                for (_, file) in self.folder_order() {
                    self.search_matches
                        .extend(self.patches[file].search(&pattern).map(|hit| (file, hit)));
                }
            }
        } else if !self.search_matches.is_empty() {
            let total = self.search_matches.len() as i64;
            let direction = request["direction"].as_i64().unwrap_or_default().signum();
            self.search_index = if direction == 0 {
                0
            } else {
                (self.search_index as i64 + direction).rem_euclid(total) as usize
            };
        }
        let Some(&(file, hit)) = self.search_matches.get(self.search_index) else {
            return json!({"total": 0});
        };
        let index = self.items.len() - self.review.files.len() + file;
        self.active_flow = None;
        self.set_position(index, 0);
        let review = (request["visible_file"].as_u64() != Some(index as u64))
            .then(|| self.snapshot(request));
        json!({"total": self.search_matches.len(), "position": self.search_index + 1,
            "hit": hit, "gutter": self.patches[file].source_gutter(hit.row),
            "review": review, "path": self.review.files[file].path,
            "head_line": self.patches[file].source_line(hit.row, false)})
    }

    fn chat_thread(&self, request: &Value, report: Option<&backend::review_report::Report>) -> Result<(String, Value)> {
        use sha2::{Digest, Sha256};
        let scope = &self.review.scope;
        let selected = request.get("chat_finding").map(|v| v.as_u64().context("Invalid finding.")).transpose()?;
        let Some(report) = report else {
            if selected.is_some() {
                bail!("This finding is no longer available.");
            }
            return Ok((scope.clone(), Value::Null));
        };
        let details = |(index, finding): (usize, &backend::review_report::Finding)| {
            let mut item = json!(finding);
            item["number"] = json!(index + 1);
            if let Some(target) = finding.target {
                if let Some(node) = self.flow.as_ref()
                    .and_then(|flow| flow.graphs.get(target.flow)?.as_ref()?.nodes.get(target.node))
                {
                    item["file"] = json!(node.file);
                    if let Some(anchor) = target.step.and_then(|step| node.anchors.get(step)) {
                        item["line"] = json!(anchor.line);
                        item["side"] = json!(anchor.side);
                    }
                }
            }
            item
        };
        if let Some(index) = selected {
            let finding = report.findings.get(index as usize).context("Unknown finding.")?;
            let id = Sha256::digest(serde_json::to_vec(finding)?);
            let mut item = details((index as usize, finding));
            item["review_summary"] = json!(report.summary);
            return Ok((format!("{scope}:{}:{}:finding:{id:x}", self.review.head, self.review.merge), item));
        }
        let findings: Vec<_> = report.findings.iter().enumerate().map(details).collect();
        Ok((scope.clone(), json!({"summary": report.summary, "findings": findings})))
    }

    fn chat_input(&self, request: &Value, report: Option<&backend::review_report::Report>) -> Result<(String, String, Value)> {
        let (scope, evidence) = self.chat_thread(request, report)?;
        let question = request["question"]
            .as_str()
            .map(str::trim)
            .filter(|s| !s.is_empty())
            .context("Enter a question about this review.")?;
        let (mut file, mut patch, mut line, mut old, _, mut flow) = self.focus();
        if let Some(path) = request["selection_file"]
            .as_str()
            .filter(|path| *path != file)
        {
            let selected_file = self
                .review
                .files
                .iter()
                .position(|file| file.path == path)
                .context("The selected file is outside this review.")?;
            patch = Some(selected_file);
            file = path.into();
            line = None;
            old = false;
            flow = Value::Null;
        }
        if let Some(number) = request["preview_line"]["line"].as_u64() {
            line = Some(number as usize);
            old = request["preview_line"]["side"] == "base";
            flow = Value::Null;
        }
        let range = &request["selection_range"];
        if request["selection"].as_str().is_some_and(|s| !s.is_empty()) && !range.is_null() {
            line = range["first"]["line"].as_u64().map(|n| n as usize);
            old = range["first"]["side"] == "base";
        }
        let mut context = json!({
            "selection_range": range,
            "pr": self.selection.pr, "head": self.review.head, "base": self.review.base,
            "merge": self.review.merge, "file": file, "flow": flow, "focused_line": line.map(|line| json!({"line": line, "side": if old { "base" } else { "head" }})),
            "side": if old { "base" } else { "head" },
            "selection": request["selection"].as_str().map(|s| s.chars().take(12000).collect::<String>()),
            "diff": patch.map(|file| self.patches[file].content.chars().take(16000).collect::<String>()),
        });
        if !evidence.is_null() {
            let key = if request.get("chat_finding").is_some() { "finding" } else { "automatic_review" };
            context[key] = evidence;
        }
        Ok((scope, question.to_owned(), context))
    }

    fn ask(&mut self, request: &Value, cancel: &AtomicBool, report: Option<&backend::review_report::Report>) -> Result<Value> {
        let (scope, question, context) = self.chat_input(request, report)?;
        let (response, draft) = Self::answer(&scope, &context, &question, cancel, |_| {})?;
        self.draft = draft;
        Ok(response)
    }

    fn answer(
        scope: &str,
        context: &Value,
        question: &str,
        cancel: &AtomicBool,
        update: impl Fn(Value),
    ) -> Result<(Value, Option<backend::review_edit::Draft>)> {
        let answer = RefCell::new(String::new());
        let error = RefCell::new(None);
        let draft = RefCell::new(None);
        backend::pi::ask_acp(
            scope,
            &backend::review_root(),
            context,
            question,
            cancel,
            |event| match event {
                backend::pi::Event::Delta(text) => {
                    answer.borrow_mut().push_str(&text);
                    update(json!({"delta":text}));
                }
                backend::pi::Event::Runtime(runtime) => update(json!({"runtime":runtime})),
                backend::pi::Event::Status(status) => update(json!({"status":status})),
                backend::pi::Event::DraftRequested(text) => {
                    draft.replace(Some(text));
                }
                backend::pi::Event::Finished(Err(text)) => {
                    error.replace(Some(text));
                }
                _ => {}
            },
        );
        if let Some(error) = error.into_inner() {
            bail!("{error}");
        }
        let answer = answer.into_inner();
        if let Some(request) = draft.into_inner() {

            let draft = match backend::review_edit::prepare(
                &backend::review_root(),
                context,
                &request,
                cancel,
            ) {
                Ok(draft) => draft,
                Err(error) => return Ok((json!({"answer": format!("{answer}\n\n{error}")}), None)),
            };
            let response = json!({"answer": answer, "blocks": super::native_markdown::blocks(&answer), "diff": draft.diff, "target": draft.target()});
            return Ok((response, Some(draft)));
        }
        Ok((json!({"answer": answer, "blocks": super::native_markdown::blocks(&answer)}), None))
    }

    fn push(&mut self) -> Result<Value> {
        let draft = self
            .draft
            .take()
            .context("Prepare an edit before pushing it.")?;
        let commit = draft.push().map_err(anyhow::Error::msg)?;
        Ok(json!({"commit": commit}))
    }
}

mod jobs;

fn dispatch(board: &mut Option<Board>, jobs: &mut jobs::Jobs, request: &Value) -> Result<Value> {
    match request["op"].as_str() {
        Some("search") => Ok(board
            .as_mut()
            .context("Open a review first.")?
            .search(request)),
        Some("home-prs") => Ok(jobs.start_home(request)),
        Some("home-pr-status") => jobs.home_status(),
        Some("pr-overview-status") => Ok(jobs.overview_status()),
        Some("preview-route") | Some("preview-start") => {
            let current = board.as_ref().context("Open a PR flow first.")?;
            let number = current.selection.pr.context("Open a PR flow first.")?;
            if !backend::repo_name().eq_ignore_ascii_case("plancraft/plancraft") {
                bail!("Preview evidence is available for Plancraft PRs.");
            }
            let index = current.active_flow.context("Open a PR flow first.")?;
            let plan = current.flow.as_ref().context("Open a PR flow first.")?;
            let title = plan.titles.get(index).context("Open a PR flow first.")?;
            let preview = backend::preview::FlowPreview::new(number, &current.review.head, index, title);
            if request["op"] == "preview-route" {
                return Ok(json!({"route": preview.route()}));
            }
            let action = request["action"].as_str().unwrap_or_default();
            if action == "setup" {
                let paths: Vec<_> = current.review.files.iter().take(40).map(|file| &file.path).collect();
                let context = json!({
                    "title": title, "description": plan.descriptions.get(index),
                    "pr_description": current.pr_metadata.as_ref().and_then(|pr| pr["body"].as_str()).map(|body| body.chars().take(4000).collect::<String>()),
                    "changed_paths": paths,
                });
                jobs.start_preview(move || backend::preview::find_setup(&context).map(|setup| json!({"setup": setup})))?;
            } else {
                let route = request["route"].as_str().context("Enter a preview page path.")?.to_owned();
                preview.set_route(&route).map_err(anyhow::Error::msg)?;
                let sign_in = action == "sign-in";
                jobs.start_preview(move || preview.capture(&route, sign_in).map(|path| json!({"image": path})))?;
            }
            Ok(json!({"running": true}))
        }
        Some("preview-status") => Ok(jobs.preview_status()),

        Some("home-pr-summaries") => Ok(jobs.home_summaries()),
        Some("start-flow-generation") => jobs.start(board.as_ref().context("Open a review first.")?),
        Some("flow-generation-status") => jobs.poll(board.as_mut().context("Open a review first.")?, request),
        Some("stop-flow-generation") => {
            jobs.stop()?;
            Ok(Value::Null)
        }
        Some("open-review-finding") => {
            let current = board.as_mut().context("Open a review first.")?;
            let report = jobs.report.as_ref().context("The review findings are unavailable.")?;
            let number = request["finding"].as_u64().context("Missing finding number.")? as usize;
            let target = report.findings.get(number).and_then(|finding| finding.target)
                .context("This finding has no flow location.")?;
            let item = Item::Node {group: target.flow, node: target.node};
            let index = current.items.iter().position(|&candidate| candidate == item)
                .context("This flow location is no longer available.")?;
            current.set_position(index, target.step.unwrap_or(0));
            Ok(current.snapshot(request))
        }
        Some("ping") => Ok(json!({"version": env!("CARGO_PKG_VERSION")})),
        Some("check-update") => Ok(json!(desktop_update::check()?)),
        Some("install-update") => {
            desktop_update::stage(
                request["version"]
                    .as_str()
                    .context("Missing update version.")?,
            )?;
            Ok(Value::Null)
        }
        Some("revision") => {
            let number = request["pr"]
                .as_u64()
                .filter(|number| *number > 0)
                .context("Open a pull request first.")?;
            let remote = backend::PrRevision::fetch(&backend::review_root(), number, None)
                .map_err(anyhow::Error::msg)?;
            let changed = request["head"] != remote.head || request["base"] != remote.base;
            Ok(json!({"changed": changed, "head": remote.head, "base": remote.base}))
        }
        Some("open") | Some("resume") => {
            jobs.clear_generation();
            let selection = if request["op"] == "resume" {
                let path = backend::state_dir().join("last-review.json");
                match fs::read(path) {
                    Ok(bytes) => serde_json::from_slice(&bytes)?,
                    Err(error) if error.kind() == io::ErrorKind::NotFound => {
                        return Ok(Value::Null)
                    }
                    Err(error) => return Err(error.into()),
                }
            } else {
                serde_json::from_value(request.clone())?
            };
            let opened = Instant::now();
            let (send, receive) = mpsc::sync_channel(1);
            let cancel = Arc::new(AtomicBool::new(false));
            let flag = cancel.clone();
            std::thread::spawn(move || {
                let _ = send.send(Board::open(selection, flag));
            });
            let (mut next, report) = receive.recv_timeout(code_flow_core::flowgen::FIRST_WAIT)
                .map_err(|error| {
                    cancel.store(true, Ordering::Relaxed);
                    anyhow::Error::msg(match error {
                        mpsc::RecvTimeoutError::Timeout => "Opening the review exceeded one minute. Check the connection and retry.",
                        mpsc::RecvTimeoutError::Disconnected => "Review preparation stopped unexpectedly. Retry opening the review.",
                    })
                })??;
            next.opened = opened;
            let mut state = next.snapshot(request);
            if let Err(error) = next.remember() {
                eprintln!("Could not save recent reviews: {error}");
                state["recent_warning"] = json!("Could not save recent reviews.");
            }
            if let Some(pr) = next.pr_metadata.as_ref() {
                jobs.start_overview(pr.clone(), overview_evidence(&next.review));
            }
            if next.pr_metadata.is_some() {
                let (interrupted, paused) = jobs::recovery(&next)?;
                state["generation_paused"] = json!(paused);
                if let Some(report) = report {
                    state["report"] = json!(report);
                    jobs.report = Some(report);
                } else if interrupted && request["op"] == "resume" {
                    state["resuming"] = jobs.start(&next)?["running"].clone();
                }
            }
            *board = Some(next);
            Ok(state)
        }
        Some("code-font-size") => {
            let size = request["size"].as_i64().and_then(|size| i32::try_from(size).ok())
                .context("Choose a code font size.")?;
            code_preferences::save_font_size(&backend::state_dir(), size)?;
            Ok(json!({"size": size}))
        }
        Some("theme") => {
            let path = backend::state_dir().join("appearance");
            let parent = path.parent().context("Missing settings directory.")?;
            fs::create_dir_all(parent)?;
            let mut pending = tempfile::NamedTempFile::new_in(parent)?;
            pending.write_all(if request["light"] == false {
                b"dark\n"
            } else {
                b"light\n"
            })?;
            pending.persist(path)?;
            Ok(Value::Null)
        }
        Some("generate-diagrams") => {
            let current = board.as_ref().context("Open a review first.")?;
            if current.review.files.is_empty() {
                bail!("There are no file changes to map.");
            }
            let settings =
                backend::pi::Selection::load(&backend::state_dir()).map_err(anyhow::Error::msg)?;
            let bytes = cancellable_operation(request, |cancel| {
                if cancel.load(std::sync::atomic::Ordering::Relaxed) {
                    bail!("Diagram generation stopped.");
                }
                backend::authored::generate(
                    &backend::review_root(),
                    &current.review,
                    cancel,
                    &|_| {},
                    &settings,
                    backend::authored::Mode::Diagrams,
                )
                .map_err(anyhow::Error::msg)
            })?;
            let next = Board::from_review(
                current.selection.clone(),
                current.review.clone(),
                current.pr_metadata.clone(),
                Some(&bytes),
            )?;
            backend::save_review_view(&next.review, ViewKind::Diagrams, Some(&bytes));
            let snapshot = next.snapshot(request);
            if let Some(pr) = next.pr_metadata.as_ref() {
                jobs.start_overview(pr.clone(), overview_evidence(&next.review));
            }
            *board = Some(next);
            Ok(snapshot)
        }
        Some("import-flow") => {
            jobs.clear_generation();
            let current = board.as_ref().context("Open a review first.")?;
            let path = request["path"]
                .as_str()
                .context("Choose a Flowgen JSON file.")?;
            let input = fs::File::open(path)?;
            const MAX_FLOW_BYTES: u64 = 20 * 1024 * 1024;
            use std::io::Read;
            let mut bytes = Vec::new();
            input.take(MAX_FLOW_BYTES + 1).read_to_end(&mut bytes)?;
            if bytes.len() as u64 > MAX_FLOW_BYTES {
                bail!("Choose a Flowgen JSON file up to 20 MB.");
            }
            let mut next = Board::from_review(
                current.selection.clone(),
                current.review.clone(),
                current.pr_metadata.clone(),
                Some(&bytes),
            )?;
            next.hide_specs = current.hide_specs;
            let kind = if next.active_flow.is_some() {
                ViewKind::Diagrams
            } else {
                ViewKind::Flows
            };
            backend::save_imported_review_view(&next.review, kind, &bytes)
                .map_err(anyhow::Error::msg)?;
            let snapshot = next.snapshot(request);
            if let Some(pr) = next.pr_metadata.as_ref() {
                jobs.start_overview(pr.clone(), overview_evidence(&next.review));
            }
            *board = Some(next);
            Ok(snapshot)
        }
        Some("open-in-zed") => {
            let board = board.as_ref().context("Open a review first.")?;
            let path = request["path"].as_str().context("Select a file first.")?;
            let coordinate = |key| {
                request[key]
                    .as_u64()
                    .and_then(|value| u32::try_from(value).ok())
            };
            backend::open_pinned_in_zed(
                &backend::review_root(),
                &board.review.head,
                path,
                coordinate("line"),
                coordinate("column"),
            )
            .map_err(anyhow::Error::msg)?;
            Ok(Value::Null)
        }
        Some("definition") => {
            let board = board.as_ref().context("Open a review first.")?;
            let path = request["path"].as_str().context("Missing source file.")?;
            if !board.review.files.iter().any(|file| file.path == path) {
                bail!("Select code from a changed file in this review.");
            }
            let position = |name| -> Result<usize> {
                request[name]
                    .as_u64()
                    .and_then(|value| usize::try_from(value).ok())
                    .filter(|value| *value > 0)
                    .with_context(|| format!("Missing source {name}."))
            };
            let found = backend::definition::lookup(
                &backend::review_root(),
                &board.review.head,
                path,
                position("line")?,
                position("column")?,
            )
            .map_err(anyhow::Error::msg)?;
            Ok(found.map_or(Value::Null, |found| {
                let syntax: Vec<_> = super::diff_syntax::source_spans(&found.path, &found.source)
                    .iter()
                    .filter_map(|span| {
                        let (kind, row, start, end) = span.parts();
                        (kind != "source").then(|| json!([kind, row, start, end]))
                    })
                    .collect();
                json!({
                    "name": found.name, "path": found.path, "line": found.line,
                    "column": found.column, "source": found.source, "syntax": syntax
                })
            }))
        }
        Some("recent") => Ok(json!({
            "recent": review_sources::read_recent(&backend::state_dir())?
        })),
        Some("branch-options") => {
            let (branches, base) =
                backend::branches(&backend::review_root(), request["fetch"] == true)
                    .map_err(anyhow::Error::msg)?;
            let matches =
                review_sources::fuzzy(request["query"].as_str().unwrap_or_default(), &branches);
            Ok(json!({"options": matches.into_iter().take(100).collect::<Vec<_>>(), "base": base}))
        }
        Some("history") => {
            let board = board.as_ref().context("Open a review first.")?;
            let (scope, _) = board.chat_thread(request, jobs.report.as_ref())?;
            let history = backend::pi::history(&scope).map_err(anyhow::Error::msg)?;
            Ok(json!({"history": history.into_iter().map(|message| json!({
                "role": message["role"], "text": message["text"],
                "file": message["context"]["file"], "focused_line":message["context"]["focused_line"],
                "selection_range": message["context"]["selection_range"], "runtime":message["runtime"],
                "blocks": super::native_markdown::blocks(message["text"].as_str().unwrap_or_default())
            })).collect::<Vec<_>>()}))
        }
        Some("conversations") => {
            let board = board.as_ref().context("Open a review first.")?;
            let Some(number) = board.selection.pr else {
                return Ok(json!({"threads": []}));
            };
            let threads = backend::discussions::load(
                &backend::review_root(),
                number,
                &AtomicBool::new(false),
            )
            .map_err(anyhow::Error::msg)?;
            let hidden = backend::discussions::hidden(number).map_err(anyhow::Error::msg)?;
            Ok(json!({"threads": threads.into_iter().map(|thread| json!({
                "id": thread.id, "hidden": hidden.contains(&thread.id),
                "title": thread.title, "comments": thread.comments
            })).collect::<Vec<_>>()}))
        }
        Some("hide-thread") => {
            let board = board.as_ref().context("Open a review first.")?;
            let number = board.selection.pr.context("Open a pull request first.")?;
            let id = request["id"]
                .as_str()
                .filter(|id| id.len() <= 512 && !id.is_empty())
                .context("Missing discussion ID.")?;
            backend::discussions::set_hidden(number, id, request["hide"] == true)
                .map_err(anyhow::Error::msg)?;
            Ok(json!({}))
        }
        Some("notes") => {
            let board = board.as_ref().context("Open a review first.")?;
            let Some(number) = board.selection.pr else {
                return Ok(json!({"text": ""}));
            };
            crate::chat::notes::review_note(number).map_err(anyhow::Error::msg)
        }
        Some("save-note") => {
            let board = board.as_ref().context("Open a review first.")?;
            let number = board
                .selection
                .pr
                .context("Open a pull request before editing its notes.")?;
            let text = request["text"].as_str().context("Missing note text.")?;
            let expected = request["version"]
                .as_str()
                .context("Reload the note before saving.")?;
            let spans = serde_json::from_value(request["spans"].clone())?;
            let version = crate::chat::notes::update_review_note(number, text, spans, expected)
                .map_err(anyhow::Error::msg)?;
            Ok(json!({"version": version}))
        }
        Some("start-chat") => jobs.start_chat(board.as_mut().context("Open a review first.")?, request),
        Some("chat-status") => jobs.chat_status(board.as_mut().context("Open a review first.")?, request),
        Some("ask") => {
            let board = board.as_mut().context("Open a review first.")?;
            cancellable_operation(request, |cancel| board.ask(request, cancel, jobs.report.as_ref()))
        }
        Some("push") => board.as_mut().context("Open a review first.")?.push(),
        Some(_) => board
            .as_mut()
            .context("Open a review first.")?
            .change(request),
        None => Err(anyhow!("Missing operation.")),
    }
}

fn cancellable_operation<T>(request: &Value, work: impl FnOnce(&AtomicBool) -> Result<T>) -> Result<T> {
    use std::{
        sync::{atomic::Ordering, mpsc},
        time::Duration,
    };
    let Some(token) = request["cancel_token"]
        .as_str()
        .filter(|token| token.len() == 32 && token.bytes().all(|byte| byte.is_ascii_hexdigit()))
    else {
        return work(&AtomicBool::new(false));
    };
    let flag = std::env::temp_dir().join(format!("code-flow-cancel-{token}"));
    let cancel = AtomicBool::new(flag.is_file());
    let result = std::thread::scope(|scope| {
        let (done, monitor) = mpsc::channel::<()>();
        let marker = &flag;
        let requested = &cancel;
        scope.spawn(move || loop {
            if marker.is_file() {
                requested.store(true, Ordering::Relaxed);
                break;
            }
            if !matches!(
                monitor.recv_timeout(Duration::from_millis(100)),
                Err(mpsc::RecvTimeoutError::Timeout)
            ) {
                break;
            }
        });
        let result = work(&cancel);
        let _ = done.send(());
        result
    });
    let _ = fs::remove_file(flag);
    result
}

pub(crate) fn serve() -> Result<()> {
    let _installation = desktop_update::hold_installation()?;
    let mut board = None;
    let mut jobs = jobs::Jobs::default();
    let mut stdout = io::stdout().lock();
    for line in io::stdin().lock().lines() {
        let line = line?;
        let result = serde_json::from_str(&line)
            .map_err(anyhow::Error::from)
            .and_then(|request| dispatch(&mut board, &mut jobs, &request));
        let response = match result {
            Ok(value) => json!({"ok": value}),
            Err(error) => json!({"error": format!("{error:#}")}),
        };
        serde_json::to_writer(&mut stdout, &response)?;
        writeln!(stdout)?;
        stdout.flush()?;
    }
    Ok(())
}
