use super::{
    behavior_graph::ordered_nodes, flow_patch::FlowPatch, model::patch_text,
    review_flow::ReviewFlow, review_position::ReviewPosition, session::ReviewSession, PatchText,
};
use crate::{
    backend::{self, Review, ViewKind},
    desktop_update,
};
use anyhow::{anyhow, bail, Context, Result};
use serde::{Deserialize, Serialize};
use serde_json::{json, Value};
use std::{
    cell::RefCell,
    collections::HashMap,
    fs,
    io::{self, BufRead, Write},
    sync::atomic::AtomicBool,
};

#[derive(Deserialize, Serialize)]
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

struct Board {
    selection: Selection,
    review: Review,
    pr_metadata: Option<Value>,
    flow: Option<ReviewFlow>,
    session: ReviewSession,
    patches: Vec<PatchText>,
    items: Vec<Item>,
    selected: usize,
    step: usize,
    draft: Option<backend::review_edit::Draft>,
    flow_patches: RefCell<HashMap<usize, FlowPatch>>,
}

impl Board {
    fn open(selection: Selection) -> Result<Self> {
        let root = backend::review_root();
        let cancel = AtomicBool::new(false);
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
            .as_deref()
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
        let mut items = Vec::new();
        if let Some(flow) = &flow {
            for (group, graph) in flow.graphs.iter().enumerate() {
                if let Some(graph) = graph {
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
        Ok(Self {
            selection,
            review,
            pr_metadata: pr,
            flow,
            session,
            patches,
            items,
            selected,
            step,
            draft: None,
            flow_patches: RefCell::new(HashMap::new()),
        })
    }

    fn set_position(&mut self, selected: usize, step: usize) {
        self.selected = selected;
        self.step = step;
        if let (Some(Item::Node { group, node }), Some(flow)) =
            (self.items.get(selected), &self.flow)
        {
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
                let key = &flow.box_reviews[group][node].key;
                json!({"title": card.title, "path": card.file, "summary": card.summary,
                    "flow": flow.titles[group], "group": group, "depth": card.depth, "column": card.sequence,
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
            Some(Item::File { file }) => (
                self.review.files[file].path.clone(),
                Some(file),
                None,
                false,
                vec![],
                Value::Null,
            ),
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

    fn connections(&self) -> Vec<[usize; 2]> {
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
                        Some([
                            *ids.get(&(group, edge.from.as_str()))?,
                            *ids.get(&(group, edge.to.as_str()))?,
                        ])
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
        let (Some(Item::Node { group, .. }), Some(flow)) =
            (self.items.get(self.selected), &self.flow)
        else {
            return Value::Null;
        };
        let mut patches = self.flow_patches.borrow_mut();
        let patch = patches
            .entry(*group)
            .or_insert_with(|| FlowPatch::build(&self.review.files, flow, *group));
        let key = format!("{}:{}:{group}", self.review.merge, self.review.head);
        let row = file.and_then(|file| {
            line.and_then(|line| patch.source_lines.get(&(file, old, line)))
                .or_else(|| patch.file_lines.get(&file))
        });
        if request["known_flow"] == key {
            return json!({"key": key, "row": row});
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
        json!({"key": key, "row": row, "rows": code, "syntax": syntax})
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
                matches!(item, Item::Node { .. }) && self.metadata(item)["approved"] == true
            })
            .count();
        let boxes = self
            .items
            .iter()
            .filter(|item| matches!(item, Item::Node { .. }))
            .count();
        let (code, syntax) = self.diff_rows(file);
        json!({
            "pr": self.selection.pr, "branch": self.selection.branch, "base": self.selection.base,
            "light_mode": fs::read_to_string(backend::state_dir().join("appearance"))
                .map_or(true, |appearance| appearance.trim() == "light"),
            "head": self.review.head, "merge": self.review.merge, "repo": backend::repo_name(), "items": self.items.iter().map(|&item| self.metadata(item)).collect::<Vec<_>>(),
            "selected": self.selected, "step": self.step, "steps": steps, "path": path,
            "overview": self.pr_metadata.as_ref().map(|pr| json!({
                "title": pr["title"], "state": pr["state"],
                "source": pr["headRefName"], "target": pr["baseRefName"],
                "purpose": backend::purpose_excerpt(pr["body"].as_str().unwrap_or_default()),
                "additions": pr["additions"], "deletions": pr["deletions"],
            })),
            "flow_diff": self.flow_diff(request, file, line, old), "diff": content, "row": row, "code_rows": code, "syntax": syntax, "connections": self.connections(), "boxes": boxes, "approved": approved
        })
    }

    fn change(&mut self, request: &Value) -> Result<Value> {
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
                let next = if value {
                    (selected + 1).min(self.items.len() - 1)
                } else {
                    selected
                };
                if request["stay"] != true {
                    self.set_position(next, 0);
                }
            }
            _ => bail!("Unknown review action."),
        }
        Ok(self.snapshot(request))
    }

    fn ask(&mut self, request: &Value) -> Result<Value> {
        let question = request["question"]
            .as_str()
            .map(str::trim)
            .filter(|s| !s.is_empty())
            .context("Enter a question about this review.")?;
        let (mut file, mut patch, mut line, old, _, flow) = self.focus();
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
        }
        let context = json!({
            "pr": self.selection.pr, "head": self.review.head, "base": self.review.base,
            "merge": self.review.merge, "file": file, "flow": flow, "focused_line": line.map(|line| json!({"line": line, "side": if old { "base" } else { "head" }})),
            "side": if old { "base" } else { "head" },
            "selection": request["selection"].as_str().map(|s| s.chars().take(12000).collect::<String>()),
            "diff": patch.map(|file| self.patches[file].content.chars().take(16000).collect::<String>()),
        });
        let answer = RefCell::new(String::new());
        let error = RefCell::new(None);
        let draft = RefCell::new(None);
        backend::pi::ask_acp(
            &self.review.scope,
            &backend::review_root(),
            &context,
            question,
            &AtomicBool::new(false),
            |event| match event {
                backend::pi::Event::Delta(text) => answer.borrow_mut().push_str(&text),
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
            self.draft = None;
            let draft = match backend::review_edit::prepare(
                &backend::review_root(),
                &context,
                &request,
                &AtomicBool::new(false),
            ) {
                Ok(draft) => draft,
                Err(error) => return Ok(json!({"answer": format!("{answer}\n\n{error}")})),
            };
            let response = json!({"answer": answer, "diff": draft.diff, "target": draft.target()});
            self.draft = Some(draft);
            return Ok(response);
        }
        Ok(json!({"answer": answer}))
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

fn dispatch(board: &mut Option<Board>, request: &Value) -> Result<Value> {
    match request["op"].as_str() {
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
        Some("open") | Some("resume") => {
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
            let next = Board::open(selection)?;
            let state = next.snapshot(request);
            *board = Some(next);
            Ok(state)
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
        Some("recent") => {
            let path = backend::state_dir().join("recent-selections.json");
            let recent = match fs::read(path) {
                Ok(content) => serde_json::from_slice::<Value>(&content)?,
                Err(error) if error.kind() == io::ErrorKind::NotFound => json!([]),
                Err(error) => return Err(error.into()),
            };
            Ok(json!({"recent": recent}))
        }
        Some("history") => {
            let board = board.as_ref().context("Open a review first.")?;
            let history = backend::pi::history(&board.review.scope).map_err(anyhow::Error::msg)?;
            Ok(json!({"history": history.into_iter().map(|message| json!({
                "role": message["role"], "text": message["text"]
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
            Ok(json!({"threads": threads.into_iter().map(|thread| json!({
                "title": thread.title, "comments": thread.comments
            })).collect::<Vec<_>>()}))
        }
        Some("notes") => {
            let board = board.as_ref().context("Open a review first.")?;
            let Some(number) = board.selection.pr else {
                return Ok(json!({"text": ""}));
            };
            let text = crate::chat::notes::review_note_text(number).map_err(anyhow::Error::msg)?;
            Ok(json!({"text": text}))
        }
        Some("ask") => board.as_mut().context("Open a review first.")?.ask(request),
        Some("push") => board.as_mut().context("Open a review first.")?.push(),
        Some(_) => board
            .as_mut()
            .context("Open a review first.")?
            .change(request),
        None => Err(anyhow!("Missing operation.")),
    }
}

pub(crate) fn serve() -> Result<()> {
    let _installation = desktop_update::hold_installation()?;
    let mut board = None;
    let mut stdout = io::stdout().lock();
    for line in io::stdin().lock().lines() {
        let line = line?;
        let result = serde_json::from_str(&line)
            .map_err(anyhow::Error::from)
            .and_then(|request| dispatch(&mut board, &request));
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
