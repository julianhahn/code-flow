const request = message => window.webkit.messageHandlers.review.postMessage(
  Object.fromEntries(Object.entries(message).filter(([, value]) => value !== undefined))
);
const state = {
  board: null, screen: "home", mode: "pr", value: "", base: "origin/main", recent: [],
  sidebar: null, light: true, zoom: .9, x: 0, y: 0, list: false, connections: false,
  reference: false, evidence: new Set(), notice: "", panels: new Map()
};
let root;
let branchDialog;
let sourceTimer;
let sourceGeneration = 0;
let searchTimer;
let draft;
let longOperation;
const reviewScope = board => board && [board.repo, board.pr, board.branch, board.base, board.head, board.merge].join(":");
const snapshot = () => ({flow_diff: true, known_flow: state.board?.flow_diff?.key,
  known_folder: state.board?.folder_map?.key});
const current = () => state.board?.items[state.board.selected];
const viewKey = board => board && [reviewScope(board), board.active_flow].join(":");
const checked = (name, value, action) => Object.assign(node("input", "check"), {
  type: "checkbox", checked: value, ariaLabel: name, onchange: e => action(e.target.checked)
});
const action = (text, run, kind) => Object.assign(button(text, kind), {onclick: run, type: "button"});
const primary = (text, run) => action(text, run, "primary");
const precise = value => String(value ?? "");
const fileName = path => precise(path).split("/").at(-1);

let operationTail = Promise.resolve();
let pendingOperations = 0;
function operate(message, apply, {quiet = false} = {}) {
  pendingOperations++;
  if (!quiet) {
    const status = root.querySelector(".revision");
    if (status) status.textContent = message.op === "generate-diagrams" ? "Generating flow diagrams…" : "Working…";
  }
  const task = operationTail.then(async () => {
    try {
      const result = await request(typeof message === "function" ? message() : message);
      state.notice = "";
      apply?.(result);
    } catch (error) {
      state.notice = String(error.message ?? error);
    } finally {
      pendingOperations--;
      if (!quiet || state.notice) render();
    }
  });
  operationTail = task.catch(error => {
    state.notice = String(error.message ?? error);
    console.error(error);
  });
  return task;
}
function acceptBoard(board, screen = "review") {
  if (!board) return;
  for (const [field, entries] of [["flow_diff", "rows"], ["folder_map", "files"]]) {
    const current = board[field];
    const previous = state.board?.[field];
    if (current && !current[entries] && previous?.key === current.key) {
      board[field] = {...previous, ...current};
    }
  }
  state.mapFocus = board.selected !== state.board?.selected;
  if (viewKey(board) !== viewKey(state.board)) {
    Object.assign(state, {zoom: .9, x: 0, y: 0});
    state.evidence.clear();
    state.evidencePivot = null;
  }
  if (reviewScope(state.board) !== reviewScope(board)) {
    state.panels.clear();
    state.noteDraft = null;
    state.fileFilter = "";
    clearTimeout(searchTimer);
    Object.assign(state, {searching:false, query:"", matches:0});
    state.revisionNotice = null;
    state.message = "";
    state.presetDraft = false;
    draft = null;
  }
  state.match = null;
  Object.assign(state, {
    board, screen, mode: board.pr ? "pr" : "branch", value: precise(board.pr ?? board.branch),
    base: board.base ?? "origin/main", light: board.light_mode, diffFocus: true
  });
}
function boardAction(op, values = {}, screen = "review") {
  return operate(() => ({op, ...snapshot(), ...values}), board => acceptBoard(board, screen));
}
function select(index, step = 0, evidence = false) {
  return boardAction("select", {index, step, evidence});
}
function approve(item = current(), index = state.board.selected, stay = false) {
  if (item) return boardAction("approve", {index, value: !item.approved, stay});
}
async function approveCurrent() {
  const valid = state.board.evidence_focus && state.board.evidence.find(file => file.index === state.board.selected);
  if (!valid) return approve();
  let next;
  await operate(() => ({op:"evidence-approve", ...snapshot(), indices:[valid.index], value:!valid.approved}), board => {
    acceptBoard(board);
    next = board;
  });
  if (next && !valid.approved) navigate(1);
}
function navigate(direction, unit = "box") {
  if (state.board) boardAction("navigate", {direction, unit});
}
function openReview(destination = "overview") {
  const value = state.value.trim();
  if (state.mode === "pr" && (!/^#?\d+$/.test(value) || Number(value.replace("#","")) < 1)) {
    return browsePullRequests(value);
  }
  if (state.mode === "branch" && !value) {
    state.notice = "Enter a branch name.";
    render();
    return;
  }
  const parameters = state.mode === "pr" ? {pr: Number(value.replace("#",""))} : {branch: value, base: state.base.trim()};
  return boardAction("open", parameters, typeof destination === "string" ? destination : "overview");
}
async function home() {
  state.screen = "home";
  render();
  await operate({op: "recent"}, setRecent);
}
function toggleSidebar(tab) {
  state.sidebar = state.sidebar === tab ? null : tab;
  render();
  loadSidebar();
}
function loadSidebar() {
  if (!state.board || !state.sidebar || state.panels.has(state.sidebar)) return;
  const tab = state.sidebar;
  const operation = {Chat: "history", Conversations: "conversations", Notes: "notes"}[tab];
  if (operation) operate({op: operation}, result => state.panels.set(tab, result));
}

function toolbar() {
  const board = state.board;
  const target = input("Find a review", state.value);
  target.classList.add("review-target");
  target.setAttribute("role", "combobox");
  target.setAttribute("aria-expanded", "false");
  target.setAttribute("aria-controls", "review-source-options");
  target.setAttribute("aria-autocomplete", "list");
  target.placeholder = "Search by PR number, title, or branch";
  const suggestions = node("div", "source-options");
  suggestions.id = "review-source-options";
  suggestions.setAttribute("role", "listbox");
  suggestions.hidden = true;
  const source = node("div", "grow review-source", target, suggestions);
  bindSourceFinder(target, suggestions);
  const base = input("Base branch", state.base);
  base.className = "base-ref";
  base.oninput = () => { state.base = base.value; };
  base.onkeydown = event => { if (event.key === "Enter") openReview(); };
  const toggle = action("◫", () => toggleSidebar(state.sidebar || "Chat"));
  toggle.setAttribute("aria-label", "Toggle review sidebar");
  const theme = node("label", "theme", checked("Light mode", state.light, light =>
    operate({op: "theme", light}, () => { state.light = light; })), "Light mode");
  const revision = state.screen === "overview" && board?.pr ? "Overview · Details and discussion on GitHub." : board ? `${board.items.filter(item => item.kind === "file").length} files · ${board.merge.slice(0, 10)} → ${board.head.slice(0, 10)} · ${board.active_flow == null ? "Diff map" : "Flow diagrams"}` : "";
  return node("section", "status-bar",
    bar(source, state.mode === "branch" ? base : [],
      action("Find", () => {
        target.focus();
        if (target.value.trim()) target.dispatchEvent(new Event("input"));
        else browsePullRequests("");
      }),
      action("Home", home), action("Refresh", () => state.screen === "review" ? checkRevision() : openReview()), toggle, action("?", shortcuts)),
    bar(node("small", "grow revision", longOperation === "generate-diagrams" ? "Generating diagrams…" : state.notice || revision),
      longOperation === "generate-diagrams" ? action("Stop generation", stopOperation) : [], theme),
    bar(state.screen === "overview" && board?.pr ? action("Open diff map", () => boardAction("folders")) : [],
    state.screen === "review" ? action("Back to overview", () => {
      state.screen = "overview";
      render();
    }) : [], board?.pr ? action("View on GitHub", () => operate({op:"view-pr", repo:board.repo, pr:board.pr}, null, {quiet:true})) : [],
    state.screen === "overview" && board?.pr ? [primary("Review flow", openFlows), action("Review with agent", composePrReview)] : [],
    state.update ? action("Install Code Flow " + state.update, () => operate({op:"install-update", version:state.update})) : []));
}

function setRecent(data) {
  Object.assign(state, {recent: data.recent, recentLast: data.last, cachedPrs: new Set(data.cached_prs.map(String))});
}
function homeSurface() {
  const branch = state.recentLast?.branch && !state.recentLast.pr;
  const requests = state.recent.filter(entry => entry.mode === "pr");
  return node("section", "publish-home with-pr-history", heading("Open a review"),
    code("Search for a pull request or branch."),
    branch ? barWithClass("home-actions", primary("Resume " + state.recentLast.branch, () => boardAction("resume-cached"))) : [],
    requests.length ? node("div", "pr-history", node("strong", "", "Pull request history"),
      requests.map(entry => {
        const resume = state.cachedPrs?.has(String(entry.value));
        const control = action(resume ? "Resume" : "Open", () => {
          if (resume) boardAction("resume-cached", {pr:Number(entry.value)});
          else {
            Object.assign(state, {mode:"pr", value:String(entry.value)});
            openReview();
          }
        });
        control.setAttribute("aria-label", `${control.textContent} PR #${entry.value} ${entry.title}`);
        return node("div", "pr-history-row", code("#" + entry.value), node("strong", "", entry.title), control);
      })) : []);
}

async function composePrReview() {
  await operate({op:"pr-review-prompt"}, response => {
    state.screen = "review";
    state.sidebar = "Chat";
    state.message = response.prompt;
    state.presetDraft = true;
  });
  loadSidebar();
  root.querySelector(".pr-review-draft-input")?.focus();
}
function overviewSurface() {
  const board = state.board;
  const pr = board.overview;
  if (!pr) return node("section", "publish-home panel", heading("Review overview"),
    code(`${board.branch} → ${board.base}`), bar(
      primary("Open review", () => { state.screen = "review"; render(); loadSidebar(); }),
      action("Review by flow", generateDiagrams), action("Import flow JSON", () => boardAction("import-flow"))));
  return node("section", "pr-overview-body", node("article", "pr-overview-card",
    node("strong", "pr-eyebrow", "PULL REQUEST  #" + board.pr), heading(pr.title),
    node("strong", "pr-state", [pr.state, pr.decision].filter(Boolean).join(" · ")),
    node("code", "pr-branches", `${pr.source} → ${pr.target}`),
    node("strong", "pr-checks", pr.checks ?? ""),
    node("div", "pr-statistics", node("strong", "", `${pr.files} changed files`),
      node("strong", "pr-added", `+${pr.additions} added`), node("strong", "pr-removed", `−${pr.deletions} removed`)),
    node("strong", "pr-purpose-label", "PURPOSE"), body(pr.purpose ?? ""),
    node("small", "pr-attribution", "From the PR description · Full details and discussion on GitHub")));
}

function openFlows() {
  const index = state.board.items.findIndex(item => item.kind === "box");
  if (index >= 0) select(index);
  else generateDiagrams();
}

async function generateDiagrams() {
  if (longOperation) return;
  longOperation = "generate-diagrams";
  state.screen = "review";
  render();
  await boardAction("generate-diagrams");
  longOperation = null;
  render();
}

async function stopOperation() {
  try {
    await request({op:"cancel", operation:longOperation});
    state.notice = "Stopping…";
    render();
  } catch (error) {
    state.notice = String(error.message ?? error);
    render();
  }
}

async function refreshReview() {
  const prior = state.board;
  const item = current();
  const priorStep = prior.step;
  await openReview("review");
  const board = state.board;
  if (!item || prior.head === board.head || prior.pr !== board.pr || prior.branch !== board.branch) return;
  const index = board.items.findIndex(candidate => candidate.kind === item.kind && candidate.path === item.path &&
    (candidate.kind === "file" || candidate.title === item.title && candidate.flow === item.flow));
  if (index >= 0) await select(index, priorStep);
}

let checkingRevision = false;
let snoozedRevision;
async function checkRevision(manual = true) {
  const board = state.board;
  if (state.screen !== "review" || !board) return;
  if (!board.pr) {
    if (manual) refreshReview();
    return;
  }
  if (checkingRevision) return;
  checkingRevision = true;
  try {
    const reply = await request({op:"revision", pr:board.pr, head:board.head, base:board.base_oid});
    if (reviewScope(board) !== reviewScope(state.board) || state.screen !== "review") return;
    if (reply.changed) {
      const key = `${board.repo}:${board.pr}:${reply.head}:${reply.base}`;
      if (manual || snoozedRevision !== key) state.revisionNotice = key;
    } else if (manual) {
      state.notice = "You’re viewing the latest revision.";
    }
  } catch (error) {
    if (manual) state.notice = String(error.message ?? error);
  } finally {
    checkingRevision = false;
    if (manual || state.revisionNotice) render();
  }
}

function revisionNotice() {
  return node("div", "screen-notice fixture-notice", node("section", "banner",
    node("div", "grow", node("strong", "", "New changes are ready"), body("This review is open on an earlier commit.")),
    action("Later", () => {
      snoozedRevision = state.revisionNotice;
      state.revisionNotice = null;
      render();
    }),
    primary("Refresh now", () => {
      state.revisionNotice = null;
      refreshReview();
    })));
}

function flows() {
  const board = state.board;
  const groups = new Map();
  board.items.forEach((item, index) => {
    if (item.kind === "box" && !groups.has(item.group)) groups.set(item.group, [item.flow, index]);
  });
  const control = picker("Flow", ...Array.from(groups.values(), group => group[0]));
  const keys = Array.from(groups.keys());
  control.selectedIndex = keys.indexOf(board.active_flow);
  control.onchange = () => select(groups.get(keys[control.selectedIndex])[1]);
  const counts = board.flow_stats ?? board;
  return barWithClass("flow-bar", board.active_flow != null ? control : picker("Review", "Changed files"),
    action(`${board.items.filter(item => item.kind === "file").length} files`, () => showSidebar("Files")), grow(),
    board.active_flow != null ? [progress(counts.approved, counts.boxes),
      action("Back to folders", () => boardAction("folders")), action("Flow details", flowDetails)]
      : groups.size ? [action("Back to flow", () => select(groups.values().next().value[1])), node("span", "folder-toolbar-end")] : []);
}
function barWithClass(name, ...items) {
  return node("div", "bar " + name, items);
}
function showSidebar(tab) {
  if (state.sidebar !== tab) toggleSidebar(tab);
}

function dialog(title, contents, ...buttons) {
  closeDialog();
  const modal = node("dialog", "fixture-dialog live-dialog", heading(title), contents, bar(grow(), buttons));
  root.append(modal);
  modal.showModal();
  modal.onclose = () => { if (branchDialog?.modal === modal) branchDialog = null; modal.remove(); };
  return modal;
}
function closeDialog() {
  root?.querySelector("dialog")?.close();
}
function shortcuts() {
  dialog("Keyboard shortcuts", node("div", "",
    body("← / →   Previous or next box"), body("↑ / ↓   Previous or next step"),
    body("⌘ + ← / →   Switch flows"), body("Enter / Space / V   Approve the selected box or file"),
    body("⌘ + F   Search changed text"), body("Middle-drag   Pan the map"), body("⌘ + wheel   Zoom around the pointer")),
    action("Browse branches", browseBranches), primary("Close", closeDialog));
}
function flowDetails() {
  const board = state.board;
  const active = current();
  dialog("Flow details", node("div", "", heading(active?.flow ?? "Flow"),
    body(`${board.flow_stats?.files ?? 0} files · ${board.flow_stats?.approved ?? 0} of ${board.flow_stats?.boxes ?? 0} boxes approved`)),
    primary("Close", closeDialog));
}
function mapOptions() {
  dialog("Map options", node("div", "",
    node("label", "bar", checked("Show all connections", state.connections, value => {
      state.connections = value;
      closeDialog();
      render();
    }), "Show all connections"),
    node("label", "bar", checked("Reference mode", state.reference, value => {
      state.reference = value;
      closeDialog();
      render();
    }), "Reference mode"),
    state.reference ? body(state.board.reference_summary ?? "") : []),
    action("Import flow JSON", () => { closeDialog(); boardAction("import-flow"); }), primary("Close", closeDialog));
}
function workspace() {
  const panel = node("div", "review-workspace" + (state.sidebar ? " with-side" : ""),
    mapLive(), codePaneLive(), state.sidebar ? sidebarLive() : []);
  const grip = node("div", "review-divider");
  grip.tabIndex = 0;
  grip.setAttribute("role", "separator");
  grip.setAttribute("aria-label", "Resize map and code panes");
  grip.setAttribute("aria-orientation", "vertical");
  const pool = state.sidebar ? "sidebarMapShare" : "mapShare";
  const defaultShare = state.sidebar ? .372 : .48;
  const left = () => state[pool] ?? defaultShare;
  const set = fraction => {
    const width = panel.clientWidth;
    const available = state.sidebar ? .775 : 1;
    const minMap = Math.min(.25, 220 / width);
    const minCode = Math.min(.32, 235 / width);
    state[pool] = Math.min(available - minCode, Math.max(minMap, fraction));
    panel.style.setProperty("--mac-map-width", state[pool] * 100 + "%");
    grip.setAttribute("aria-valuenow", Math.round(state[pool] * 100));
  };
  panel.style.setProperty("--mac-map-width", left() * 100 + "%");
  grip.setAttribute("aria-valuenow", Math.round(left() * 100));
  let drag;
  grip.onpointerdown = event => {
    if (event.button !== 0) return;
    if (event.isTrusted) grip.setPointerCapture(event.pointerId);
    drag = {x:event.clientX, share:left()};
    grip.classList.add("dragging");
    event.preventDefault();
  };
  grip.onpointermove = event => {
    if (drag) set(drag.share + (event.clientX - drag.x) / panel.clientWidth);
  };
  const stop = () => { drag = null; grip.classList.remove("dragging"); };
  grip.onpointerup = stop;
  grip.onlostpointercapture = stop;
  grip.ondblclick = () => set(defaultShare);
  grip.onkeydown = event => {
    if (!["ArrowLeft", "ArrowRight", "Home"].includes(event.key)) return;
    event.preventDefault();
    event.stopPropagation();
    set(event.key === "Home" ? defaultShare : left() + (event.key === "ArrowLeft" ? -.025 : .025));
  };
  panel.append(grip);
  return panel;
}

function render() {
  const previous = root?.querySelector(".live-diff");
  const previousSearch = root?.querySelector(".live-search");
  const searchFocus = document.activeElement === previousSearch && previousSearch
    ? [previousSearch.selectionStart, previousSearch.selectionEnd] : null;
  const scroll = [previous?.scrollLeft ?? 0, previous?.scrollTop ?? 0];
  const review = state.screen === "review" && state.board;
  const appearance = review ? state.board.active_flow == null ? " folder-review" : "" :
    state.screen === "home" ? " publish-view dashboard live-overview" :
    state.board?.pr ? " pr-overview" : " live-overview";
  const page = node("main", "full-review publish-review" + appearance, toolbar(),
    review ? [flows(), workspace()] : state.screen === "overview" && state.board
      ? overviewSurface() : homeSurface());
  root = reviewScene(tokens, page, !state.light);
  if (review && state.revisionNotice) root.append(revisionNotice());
  document.body.replaceChildren(root);
  layOutFlowMap();
  paintCamera();
  keepSelectionVisible();
  const diff = root.querySelector(".live-diff");
  if (diff) {
    diff.scrollTo(...scroll);
    if (state.diffFocus) {
      state.diffFocus = false;
      diff.querySelector(".diff-match, .focused")?.scrollIntoView({block:"nearest", inline:"nearest"});
    }
  }
  if (searchFocus) {
    const field = root.querySelector(".live-search");
    field?.focus();
    field?.setSelectionRange(...searchFocus);
  }
}

document.addEventListener("keydown", event => {
  if (root.querySelector("dialog[open]")) return;
  if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === "f") {
    event.preventDefault();
    openSearch();
    return;
  }
  if (event.target.closest("input,textarea,select,button") || state.screen !== "review") return;
  const key = event.key;
  if (["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown"].includes(key)) {
    event.preventDefault();
    const horizontal = key === "ArrowLeft" || key === "ArrowRight";
    navigate(key === "ArrowLeft" || key === "ArrowUp" ? -1 : 1,
      horizontal ? event.metaKey || event.ctrlKey ? "flow" : "box" : "step");
  } else if (["Enter", " ", "v", "V"].includes(key)) {
    event.preventDefault();
    approveCurrent();
  }
});

async function start() {
  render();
  let startup;
  try {
    await request({op:"ping"});
    startup = await request({op:"startup-mode"});
    if (startup.fixture) {
      const board = await request({op:"resume-cached", ...snapshot()});
      acceptBoard(board);
    } else {
      setRecent(await request({op:"recent"}));
    }
  } catch (error) {
    state.notice = String(error.message ?? error);
    render();
    return;
  }
  render();
  await request({op:"ready"});
  if (startup.smoke) return;
  try {
    const update = await request({op:"check-update"});
    if (update?.version) {
      state.update = update.version;
      render();
    }
  } catch {}
}
start();
setInterval(() => checkRevision(false), 90_000);
