use super::*;
use backend::{
    authored::{self, Progress},
    home_prs, home_summaries, review_report,
};

#[derive(Default)]
pub(super) struct Jobs {
    chat: Option<ChatJob>,
    generation: Option<Generation>,
    overview: Option<OverviewJob>,
    preview: Option<mpsc::Receiver<backend::Result<Value>>>,
    pub(super) report: Option<review_report::Report>,
    summaries: Option<HomeSummaries>,
    home_preview: Option<mpsc::Receiver<Vec<home_prs::HomePullRequest>>>,
    fetching_home: Option<
        mpsc::Receiver<
            std::result::Result<Vec<home_prs::HomePullRequest>, home_prs::HomePullRequestError>,
        >,
    >,
}

struct OverviewJob {
    cancel: Arc<AtomicBool>,
    updates: mpsc::Receiver<backend::Result<Option<backend::pr_overview::Overview>>>,
}

impl Drop for OverviewJob {
    fn drop(&mut self) {
        self.cancel.store(true, Ordering::Release);
    }
}

enum Event {
    Activity(String),
    Diagram(Vec<u8>),
    Fallback(Vec<u8>, String),
    Generated(Vec<u8>),
    Reviewing,
    Finished(Option<String>, Option<review_report::Report>),
}

pub(super) fn recovery(board: &Board) -> Result<(bool, bool)> {
    let selection = backend::pi::Selection::load(&backend::state_dir()).map_err(anyhow::Error::msg)?;
    let path = authored::cache_path(&board.review, &selection, authored::Mode::Diagrams)
        .map_err(anyhow::Error::msg)?;
    let previous = backend::state_dir().join("authored-flows-v14").join(path.file_name().unwrap());
    let migrate = !path.exists() && !["running", "partial", "draft"].iter().any(|ext| path.with_extension(ext).exists());
    let paused = path.with_extension("paused").exists() || (migrate && previous.with_extension("paused").exists());
    let interrupted = (migrate && (previous.with_extension("running").exists() ||
        previous.with_extension("partial").exists() ||
        backend::saved_bundle(&board.review, ViewKind::Diagrams).flatten().is_some_and(|b| authored::legacy_long_plan(&b)))) ||
        path.with_extension("running").exists() ||
        (!path.exists() && (path.with_extension("partial").exists() || path.with_extension("draft").exists()));
    Ok((!paused && interrupted, paused))
}

struct Generation {
    path: std::path::PathBuf,
    fallback: Option<String>,
    ready: bool,
    cancel: Arc<AtomicBool>,
    updates: mpsc::Receiver<Event>,
    started: Instant,
    status: String,
    model: String,
}

impl Drop for Generation {
    fn drop(&mut self) {
        self.cancel.store(true, Ordering::Release);
    }
}

type SummaryRows = Vec<(u64, Option<String>)>;

struct HomeSummaries {
    cancel: Arc<AtomicBool>,
    updates: mpsc::Receiver<(bool, SummaryRows)>,
}

impl Drop for HomeSummaries {
    fn drop(&mut self) {
        self.cancel.store(true, Ordering::Release);
    }
}

impl Jobs {
    pub(super) fn clear_generation(&mut self) {
        self.generation.take();
        self.overview.take();
        self.report.take();
    }

    pub(super) fn start_overview(&mut self, pr: Value, evidence: Value) {
        let cancel = Arc::new(AtomicBool::new(false));
        let worker_cancel = Arc::clone(&cancel);
        let (sender, updates) = mpsc::channel();
        std::thread::spawn(move || {
            let deadline = Instant::now() + std::time::Duration::from_secs(60);
            let result = backend::pr_overview::overview_for_pr(&pr, &evidence, &worker_cancel, deadline);
            let _ = sender.send(result);
        });
        self.overview = Some(OverviewJob { cancel, updates });
    }

    pub(super) fn overview_status(&mut self) -> Value {
        let Some(job) = &self.overview else { return json!({"running": false}); };
        let result = match job.updates.try_recv() {
            Ok(result) => result,
            Err(mpsc::TryRecvError::Empty) => return json!({"running": true}),
            Err(mpsc::TryRecvError::Disconnected) => Err("The overview worker exited.".into()),
        };
        self.overview.take();
        match result {
            Ok(overview) => json!({"running": false, "overview": overview}),
            Err(error) => json!({"running": false, "error": error}),
        }
    }

    pub(super) fn start_preview(&mut self, work: impl FnOnce() -> backend::Result<Value> + Send + 'static) -> Result<()> {
        if self.preview.is_some() {
            bail!("A preview operation is already running.");
        }
        let (sender, receiver) = mpsc::channel();
        std::thread::spawn(move || { let _ = sender.send(work()); });
        self.preview = Some(receiver);
        Ok(())
    }

    pub(super) fn preview_status(&mut self) -> Value {
        let Some(job) = &self.preview else { return json!({"running": false}); };
        let result = match job.try_recv() {
            Ok(result) => result,
            Err(mpsc::TryRecvError::Empty) => return json!({"running": true}),
            Err(mpsc::TryRecvError::Disconnected) => Err("The preview worker exited.".into()),
        };
        self.preview.take();
        match result {
            Ok(data) => data,
            Err(error) => json!({"error": error}),
        }
    }

    pub(super) fn stop(&self) -> Result<()> {
        if let Some(job) = &self.generation {
            job.cancel.store(true, Ordering::Release);
            fs::write(job.path.with_extension("paused"), [])?;
        }
        Ok(())
    }

    pub(super) fn start(&mut self, current: &Board) -> Result<Value> {
        if self.generation.is_some() {
            return Ok(json!({"running": true}));
        }
        if current.review.files.is_empty() {
            return Ok(json!({"running": false}));
        }
        self.report.take();
        let selection =
            backend::pi::Selection::load(&backend::state_dir()).map_err(anyhow::Error::msg)?;
        let model = selection.generation_label();
        let path = authored::cache_path(&current.review, &selection, authored::Mode::Diagrams)
            .map_err(anyhow::Error::msg)?;
        fs::write(path.with_extension("running"), [])?;
        let paused = path.with_extension("paused");
        if paused.exists() { fs::remove_file(paused)?; }
        let started = current.opened;
        let cached = backend::saved_bundle(&current.review, ViewKind::Diagrams).flatten().filter(|b| !authored::legacy_long_plan(b));
        let review = current.review.clone();
        let pr = current.pr_metadata.clone();
        let (send, updates) = mpsc::channel();
        let cancel = Arc::new(AtomicBool::new(false));
        let worker_cancel = cancel.clone();
        std::thread::spawn(move || {
            let root = backend::review_root();
            let progress = |event: Progress<'_>| {
                let event = match event {
                    Progress::Status(status) => Event::Activity(status.to_owned()),
                    Progress::Plan(titles, ready) => {
                        Event::Activity(format!("{ready}/{} flows ready", titles.len()))
                    }
                    Progress::Ready(bytes, ready, total) => {
                        let _ = send.send(Event::Diagram(bytes.to_vec()));
                        Event::Activity(format!("{ready}/{total} flows ready"))
                    }
                    Progress::Fallback(bytes, label) => Event::Fallback(bytes.to_vec(), label.into()),
                };
                let _ = send.send(event);
            };
            let generated = cached.map_or_else(
                || {
                    authored::generate_at(
                        &root,
                        &review,
                        &worker_cancel,
                        &progress,
                        &selection,
                        authored::Mode::Diagrams, started,
                    )
                },
                Ok,
            );
            let result = generated.and_then(|bytes| {
                super::super::Canvas::validate_review(&bytes, &review)?;
                backend::save_review_view(&review, ViewKind::Diagrams, Some(&bytes));
                let bundle: Value =
                    serde_json::from_slice(&bytes).map_err(|error| error.to_string())?;
                let _ = send.send(Event::Generated(bytes));
                let Some(pr) = pr.filter(|_| !worker_cancel.load(Ordering::Acquire)) else {
                    return Ok(None);
                };
                if review_report::targets(&bundle).is_empty() {
                    return Ok(None);
                }
                let _ = send.send(Event::Reviewing);
                review_report::generate(root, &pr, &bundle, &worker_cancel).map(Some)
            });
            let event = match result {
                Ok(report) => Event::Finished(None, report),
                Err(error) => Event::Finished(Some(error), None),
            };
            let _ = send.send(event);
        });
        self.generation = Some(Generation {
            cancel,
            updates,
            started, path, ready: false, fallback: None,
            status: "Preparing flows…".into(),
            model,
        });
        Ok(json!({"running": true}))
    }

    pub(super) fn poll(&mut self, board: &mut Board, request: &Value) -> Result<Value> {
        let Some(job) = self.generation.as_mut() else {
            return Ok(json!({"running": false}));
        };
        let mut bundle = None;
        let mut done = None;
        loop {
            match job.updates.try_recv() {
                Ok(Event::Activity(status)) => job.status = status,
                Ok(Event::Diagram(bytes) | Event::Generated(bytes)) => {
                    job.ready = true;
                    job.fallback = None;
                    bundle = Some(bytes);
                }
                Ok(Event::Fallback(bytes, label)) => {
                    if !job.ready {
                        job.fallback = Some(label);
                        bundle = Some(bytes);
                    }
                }
                Ok(Event::Reviewing) => job.status = "Automatic PR review is running…".into(),
                Ok(Event::Finished(error, report)) => {
                    done = Some((error, report));
                    break;
                }
                Err(mpsc::TryRecvError::Empty) => break,
                Err(mpsc::TryRecvError::Disconnected) => {
                    done = Some((Some("Flow generation stopped unexpectedly.".into()), None));
                    break;
                }
            }
        }
        let mut snapshot = None;
        if let Some(bytes) = bundle {
            let id = {
                use sha2::{Digest, Sha256};
                format!("{:x}", Sha256::digest(&bytes))
            };
            if board.view_id != id {
                let mut next = Board::from_review(
                    board.selection.clone(),
                    board.review.clone(),
                    board.pr_metadata.clone(),
                    Some(&bytes),
                )?;
                next.hide_specs = board.hide_specs;
                snapshot = Some(next.snapshot(request));
                *board = next;
            }
        }
        let elapsed = job.started.elapsed().as_secs();
        // Leave time for the desktop poll and repaint before the one-minute boundary.
        if !job.ready && job.fallback.is_none()
            && code_flow_core::flowgen::first_remaining(job.started.elapsed()) <= std::time::Duration::from_millis(500) {
            job.fallback = Some("Source available · Detailed flows are still being prepared".into());
        }
        let fallback = job.fallback.clone();
        let status = job.status.clone();
        if let Some((error, report)) = done {
            let _ = fs::remove_file(job.path.with_extension("running"));
            self.generation.take();
            self.report = report;
            return Ok(
                json!({"running": false, "snapshot": snapshot, "fallback":fallback, "error": error, "report": self.report}),
            );
        }
        Ok(
            json!({"running": true, "snapshot": snapshot, "fallback":fallback, "status": status, "elapsed": elapsed, "model": job.model}),
        )
    }

    pub(super) fn start_home(&mut self, request: &Value) -> Value {
        if self.fetching_home.is_some() {
            return json!({"loading": true});
        }
        let author = request["author"]
            .as_str()
            .filter(|author| !author.is_empty())
            .map(str::to_owned);
        let (send, receive) = mpsc::channel();
        let (preview, first) = mpsc::channel();
        self.home_preview = Some(first);
        std::thread::spawn(move || {
            let result = home_prs::home_pull_requests(author.as_deref(), |rows| {
                let _ = preview.send(rows);
            });
            let _ = send.send(result);
        });
        self.fetching_home = Some(receive);
        json!({"loading": true})
    }

    pub(super) fn home_status(&mut self) -> Result<Value> {
        if let Some(rows) = self.home_preview.as_ref().and_then(|rx| rx.try_recv().ok()) {
            self.home_preview.take();
            return Ok(json!({"loading": true, "preview": rows}));
        }
        let Some(fetch) = &self.fetching_home else {
            return Ok(json!({"loading": false}));
        };
        let result = match fetch.try_recv() {
            Ok(result) => result,
            Err(mpsc::TryRecvError::Empty) => return Ok(json!({"loading": true})),
            Err(mpsc::TryRecvError::Disconnected) => {
                self.fetching_home.take();
                return Ok(json!({"error": "Pull request lookup stopped unexpectedly."}));
            }
        };
        self.fetching_home.take();
        self.summaries.take();
        let prs = match result {
            Ok(prs) => prs,
            Err(error) => {
                return Ok(json!({"error": match error {
                    home_prs::HomePullRequestError::SignInRequired => "Sign in with gh auth login, then refresh.".to_owned(),
                    home_prs::HomePullRequestError::CliUnavailable => "GitHub CLI is unavailable.".to_owned(),
                    home_prs::HomePullRequestError::Load(error) => error,
                }}))
            }
        };
        let mut inputs = Vec::<(Vec<u64>, Arc<home_summaries::Input>)>::new();
        let mut by_key = HashMap::<String, usize>::new();
        for pr in &prs {
            let Some(input) = home_summaries::Input::from_description(&pr.description) else {
                continue;
            };
            let index = *by_key.entry(input.key.clone()).or_insert_with(|| {
                inputs.push((Vec::new(), Arc::new(input)));
                inputs.len() - 1
            });
            inputs[index].0.push(pr.number);
        }
        let state = backend::state_dir();
        let mut ready = SummaryRows::new();
        let mut goals = SummaryRows::new();
        let (send, updates) = mpsc::channel();
        let cancel = Arc::new(AtomicBool::new(false));
        let mut started = false;
        // Independent workers keep a slow or invalid stack reply from delaying PR summaries.
        for (stack, inputs, output) in [
            (true, home_summaries::stack_inputs(&prs), &mut goals),
            (false, inputs, &mut ready),
        ] {
            let refs = inputs.iter().map(|(_, input)| input.clone()).collect::<Vec<_>>();
            let cached = home_summaries::cached(&state, &refs);
            let mut missing = Vec::new();
            for (numbers, input) in inputs {
                if let Some(summary) = cached.get(&input.key) {
                    output.extend(numbers.into_iter().map(|number| (number, summary.clone())));
                } else {
                    missing.push((numbers, input));
                }
            }
            if missing.is_empty() {
                continue;
            }
            started = true;
            let send = send.clone();
            let state = state.clone();
            let worker_cancel = cancel.clone();
            std::thread::spawn(move || {
                for batch in missing.chunks(if stack { 4 } else { 8 }) {
                    if worker_cancel.load(Ordering::Acquire) {
                        break;
                    }
                    let inputs = batch.iter().map(|(_, input)| input.clone()).collect::<Vec<_>>();
                    let Ok(generated) = home_summaries::generate(&state, &inputs, &worker_cancel)
                    else {
                        break;
                    };
                    let values = batch.iter().flat_map(|(numbers, input)| {
                        let summary = generated.get(&input.key);
                        numbers.iter().filter_map(move |number| Some((*number, summary?.clone())))
                    }).collect();
                    if send.send((stack, values)).is_err() {
                        break;
                    }
                }
            });
        }
        if started {
            self.summaries = Some(HomeSummaries { cancel, updates });
        }
        Ok(json!({"pull_requests": prs, "summaries": ready, "stack_goals": goals, "running": self.summaries.is_some()}))
    }

    pub(super) fn home_summaries(&mut self) -> Value {
        let mut ready = SummaryRows::new();
        let mut goals = SummaryRows::new();
        if let Some(job) = &self.summaries {
            loop {
                match job.updates.try_recv() {
                    Ok((true, batch)) => goals.extend(batch),
                    Ok((false, batch)) => ready.extend(batch),
                    Err(mpsc::TryRecvError::Empty) => break,
                    Err(mpsc::TryRecvError::Disconnected) => {
                        self.summaries.take();
                        break;
                    }
                }
            }
        }
        json!({"summaries": ready, "stack_goals": goals, "running": self.summaries.is_some()})
    }
}

enum ChatEvent {
    Update(Value),
    Done(Result<(Value, Option<backend::review_edit::Draft>)>),
}

struct ChatJob {
    token: String,
    comparison: (String, String, String),
    updates: mpsc::Receiver<ChatEvent>,
}

impl Jobs {
    pub(super) fn start_chat(&mut self, board: &mut Board, request: &Value) -> Result<Value> {
        if self.chat.is_some() {
            bail!("A reply is already in progress.");
        }
        let token = request["cancel_token"].as_str()
            .filter(|s| s.len() == 32 && s.bytes().all(|b| b.is_ascii_hexdigit()))
            .context("Missing chat turn ID.")?.to_owned();
        let (question, context) = board.chat_input(request)?;
        let scope = board.review.scope.clone();
        let comparison = (scope.clone(), board.review.head.clone(), board.review.merge.clone());
        let (sender, updates) = mpsc::channel();
        let cancel_request = json!({"cancel_token":token});
        std::thread::Builder::new().name("review-chat".into()).spawn(move || {
            let result = cancellable_operation(&cancel_request, |cancel| {
                Board::answer(&scope, &context, &question, cancel, |event| {
                    let _ = sender.send(ChatEvent::Update(event));
                })
            });
            let _ = sender.send(ChatEvent::Done(result));
        })?;
        board.draft = None;
        self.chat = Some(ChatJob { token, comparison, updates });
        Ok(json!({"running":true}))
    }

    pub(super) fn chat_status(&mut self, board: &mut Board, request: &Value) -> Result<Value> {
        let job = self.chat.as_ref().context("No active chat turn.")?;
        if request["cancel_token"].as_str() != Some(&job.token) {
            bail!("The active chat turn changed.");
        }
        let current = job.comparison.0 == board.review.scope && job.comparison.1 == board.review.head
            && job.comparison.2 == board.review.merge;
        let mut events = Vec::new();
        loop {
            match job.updates.try_recv() {
                Ok(ChatEvent::Update(event)) => events.push(event),
                Ok(ChatEvent::Done(result)) => {
                    self.chat = None;
                    if !current {
                        return Ok(json!({"running":false, "detached":true}));
                    }
                    return match result {
                        Ok((mut response, draft)) => {
                            board.draft = draft;
                            response["events"] = json!(events);
                            response["running"] = json!(false);
                            Ok(response)
                        }
                        Err(error) => Ok(json!({"running":false,"events":events,"failure":error.to_string()})),
                    };
                }
                Err(mpsc::TryRecvError::Empty) => {
                    return Ok(if current { json!({"running":true,"events":events}) }
                        else { json!({"running":true,"detached":true}) });
                }
                Err(mpsc::TryRecvError::Disconnected) => {
                    self.chat = None;
                    bail!("The chat worker stopped.");
                }
            }
        }
    }
}
