import calls from "./call-lanes.fixture.json";
import chatTurn from "./streaming-chat.fixture.json";
import longOverview from "./long-overview.fixture.json";
import longFinding from "./finding.fixture.json";
import goalFlows from "./review-goals.fixture.json";
import lanes from "./return-lanes.fixture.json";
import stackEntries from "./review-stack.fixture.json";
import inboxEntries from "./review-inbox.fixture.json";
import tokens from "./tokens.json";
import publishing from "./publish-review.fixture.json";
import folderFixture from "./folder-review.fixture.json";

export const card = {
  title: "Split the discount", path: "italianInvoiceDiscount.ts", activeStep: 1,
  steps: ["Add up the VAT group amounts.",
    "Return no positions if the total has the wrong sign or is zero.",
    "Add the current VAT group’s net amount to the running total.",
    "Round the discount for the running total to whole cents.",
    "Update how much of the discount has been allocated."],
};
export const nextCard = {
  title: "Return the updated invoice", path: "italianInvoiceDiscount.ts", approved: true,
  steps: ["Return the discount positions and updated totals."],
};

const el = (tag, cls, ...children) => Object.assign(document.createElement(tag), {className: cls});
function node(tag, cls, ...children) {
  const instance = el(tag, cls);
  instance.append(...children.flat());
  return instance;
}
const button = (text, kind = "") => node("button", kind, text);
const label = text => node("small", "", text);
const bar = (...items) => node("div", "bar", ...items);
const grow = () => node("span", "grow");
const heading = text => node("h1", "", text);
const body = (...content) => node("p", "", ...content);
const code = text => node("code", "", text);
const input = (name, value = "") => Object.assign(node("input", "grow"), {ariaLabel: name, value});
function picker(name, ...options) {
  return Object.assign(node("select", "", options.map(text => node("option", "", text))), {ariaLabel: name});
}

export function scene(children, dark = false, tight = false) {
  const root = node("div", (tight ? "scene tight" : "scene") + (dark ? " dark" : ""), children);
  const { dark: darkTokens, ...light } = tokens;
  for (const [key, value] of Object.entries(dark ? {...light, ...darkTokens} : light)) {
    root.style.setProperty("--cf-" + key, typeof value === "number" ? value + "px" : value);
  }
  return root;
}

export function mapCard(data, selected = false) {
  const checkbox = Object.assign(node("input", "check"), {
    type: "checkbox", checked: !!data.approved, ariaLabel: "Approve " + data.title,
  });
  return node("article", ["card", selected && "selected", data.approved && "checked"].filter(Boolean).join(" "),
    node("header", "", node("strong", "", data.title), checkbox, label(data.path)),
    node("ol", "", data.steps.map((text, index) => {
      const row = button(text, selected && index === data.activeStep ? "active" : "");
      if (row.className) row.setAttribute("aria-current", "step");
      return node("li", "", row);
    })));
}

export const cardFrame = (...children) => node("div", "card-frame", children);
export const compactMap = () => node("div", "card-frame compact-map", mapCard(nextCard));
function commands(branch, dark, value, inbox = false) {
  const target = input(branch ? "Branch" : "Pull request", value);
  if (inbox) target.placeholder = "PR number";
  const source = node("div", "bar review-source", target);
  if (branch) source.append(Object.assign(input("Base branch", "origin/main"), {className:"base-ref"}), button("Browse"));
  return node("div", "bar commands" + (inbox ? " inbox-commands" : ""),
    Object.assign(button("Code Flow", "home-link"), {ariaLabel: "Home"}),
    picker("Review source", ...(branch ? ["Branch", "Pull request"] : ["Pull request", "Branch"])),
    source, button(inbox ? "Open" : "Refresh", "primary"), grow(),
    Object.assign(button("Sidebar"), {ariaLabel: "Toggle review sidebar"}),
    node("label", "theme", Object.assign(node("input", ""), {type: "checkbox", checked: !dark}), "Light mode"),
    button("Help"));
}

export const statusBar = (fixture = false, dark = false, folder = false) => node("section", "status-bar",
  commands(fixture, dark, fixture ? "origin/feature/publishing" : "27698"),
  bar(node("small", "grow revision", fixture ? "7 files · 83892e14a6 → 8f6a172933 · " + (folder ? "Diff map" : "Flow diagrams")
      : "24 files · 11de6b089b → 2bb16eb762 · Flow diagrams")),
  bar(button("Back to overview"), fixture ? [] : button("View on GitHub")));
export function progress(done = 3, total = 9) {
  return node("section", "progress", node("strong", "", (total - done) + (total - done === 1 ? " box left" : " boxes left")),
    label(done + "/" + total), Object.assign(node("progress", ""), {max: total, value: done}));
}
export const flowBar = (fixture = false) => node("div", "bar flow-bar", fixture ? [] : node("strong", "", "Flow 2 of 6"),
  picker("Flow", fixture ? "Publish the document" : "Open the PDF preview from a draft invoice"), fixture ? [] : button("Next flow →"),
  button(fixture ? "7 files" : "11 files"),
  grow(), fixture ? progress(1, 2) : progress(), button("Back to folders"), button("Flow details"));
export const mapToolbar = (fixture = false) => node("header", "bar map-toolbar",
  node("strong", "grow", "Flow map"),
  button("← Back"), button("Next →"), button("−"), button("85%"), button("+"), button("Fit"),
  fixture ? button("List") : []);
export const connectedMap = () => node("section", "board", node("div", "connector", node("i", "")),
  node("div", "placed first", mapCard(card, true)), node("div", "placed second", mapCard(nextCard)));
export const mapScene = () => node("section", "map", mapToolbar(), connectedMap());
export const evidenceCard = () => node("article", "evidence", bar(button("○", "round"),
  node("span", "grow", "de/editor.json"), button("Approve")),
  body("Adds German copy for the discount note."), diffView());
export const stepHeader = () => node("header", "step-header",
  bar(node("strong", "grow accent", card.title), label("2 / 5"), button("↑"), button("↓")),
  heading(card.steps[1]), body("Each VAT group gets a position with its share of the discount."));
export const diffToolbar = () => node("div", "bar diff-toolbar",
  node("code", "grow", "pkgs/document/src/italianInvoiceDiscount.ts"), label("+21 / −5"), button("Code"));
export function diffView() {
  const line = (number, sign, text, kind, token) => node("div", "code-line " + kind,
    node("span", "number", number), node("span", "sign", sign), node("span", "token", token), text);
  return node("section", "diff",
    line("67", " ", " totals = collectVatTotals()", "", "const"),
    line("68", "−", " oldParts.map(eachTax)", "deleted", "return"),
    line("69", "+", " sign = document.type === 'invoiceCancellation' ? -1 : 1", "inserted", "const"),
    line("70", "+", " (total * sign <= 0) return []", "focused", "if"),
    line("71", "+", " lines: DiscountLine[] = []", "inserted", "const"),
    line("72", " ", " lines", "", "return"));
}
export const reviewFooter = () => node("footer", "bar review-footer",
  node("small", "grow", "Line 70 · Selected step"), button("Mark file viewed"), button("Approve box", "primary"));
export const codePane = () => node("section", "code-pane", stepHeader(), diffToolbar(), diffView(), reviewFooter());
function message(role, text, author = false) {
  const item = node("article", author ? "message author" : "message",
    node("strong", "accent", role), body(text));
  item.tabIndex = 0;
  item.addEventListener("copy", event => {
    if (!window.getSelection().isCollapsed || !event.clipboardData) return;
    event.clipboardData.setData("text/plain", text);
    event.preventDefault();
  });
  item.addEventListener("paste", event => {
    const box = item.closest(".sidebar-body")?.querySelector(".composer textarea");
    const value = event.clipboardData?.getData("text/plain");
    if (!box || !value) return;
    event.preventDefault();
    box.setRangeText(value, box.selectionStart, box.selectionEnd, "end");
    box.focus();
  });
  return item;
}

function chatComposer() {
  const box = Object.assign(node("textarea", ""), {
    rows: 1, ariaLabel: "Chat message", title: "Enter to send, Shift+Enter for a new line",
    placeholder: "Ask a question or request a change…"
  });
  box.addEventListener("keydown", event => {
    if (event.key === "Enter" && !event.shiftKey && !event.ctrlKey && !event.altKey && !event.isComposing) {
      event.preventDefault();
      box.parentElement.querySelector(".primary").click();
    }
  });
  return box;
}

export function sideBar(tab = "Chat") {
  const sections = {
    Chat: () => [bar(code("Review chat · Codex ACP"), grow(), button("Copy chat")),
      message("You", "Why do we round the running total?", true),
      message("Agent", "Rounding the running total lets each VAT group get its share while keeping the final sum exact."),
      node("div", "bar composer", chatComposer(),
        button("Send", "primary"), button("Stop"))],
    Files: () => [node("strong", "", "Changed files"), ...["italianInvoiceDiscount.ts", "editor.json"].map(file =>
      node("div", "bar file-row", node("code", "grow", file), button("Viewed")))],
    Conversations: () => [node("strong", "", "Review conversations"), button("Show resolved"),
      message("Reviewer · Line 70", "Can we make this condition easier to read?")],
    Notes: () => [node("strong", "", "Review notes"), Object.assign(node("textarea", "notes"), {
      ariaLabel: "Review notes", value: "Check how rounding behaves for mixed VAT groups.",
    }), button("Save note")],
  };
  return node("aside", "sidebar", node("nav", "bar tabs", Object.keys(sections)
    .map(text => button(text, text === tab ? "tab selected-tab" : "tab"))),
    node("div", "sidebar-body", sections[tab]()));
}
export const dashboard = () => node("section", "dashboard panel", heading("Recent reviews"),
  ["Open the PDF preview from a draft invoice", "Review document publishing"].map((title, i) =>
    node("article", "recent", node("strong", "", title), label(i ? "Pull request #42" : "Pull request #27698"), button("Open review"))));
export const overview = () => node("section", "dashboard panel", node("span", "accent", "Pull request #27698"),
  heading("Show the invoice discount in the PDF"),
  body("The editor shows one discount. The PDF prints one discount position per VAT group."),
  bar(button("Open flows", "primary"), button("Open diff"), button("View on GitHub")),
  node("section", "banner", node("strong", "", "Checks passed"), label("24 changed files")));
export const folders = () => node("section", "dashboard panel", heading("Changed files"),
  node("div", "folders", ["Frontend", "Shared", "Backend"].map((title, i) =>
    node("section", "", node("strong", "", title), label((i + 2) + " files"), evidenceCard()))));
export const refreshNotice = () => node("section", "banner",
  node("div", "grow", node("strong", "", "New changes are ready"), body("This review is open on an earlier commit.")),
  button("Later"), button("Refresh now", "primary"));
export const help = () => node("section", "dialog panel", node("h2", "", "Keyboard shortcuts"),
  ["← / →   Previous or next box", "↑ / ↓   Previous or next step", "Space / V   Approve box",
   "Ctrl + ← / →   Switch flows"].map(body), button("Close"));
export const editPreview = () => node("section", "dialog panel", node("h2", "", "Review proposed edit"), diffView(),
  bar(grow(), button("Keep reviewing"), button("Push edit", "primary")));
export function fullScreen(content, showFlow = false) {
  return node("main", "full-review", statusBar(), showFlow ? flowBar() : [], content);
}
export const fullReview = (side = null) => fullScreen(
  node("div", side ? "review-workspace with-side" : "review-workspace", mapScene(), codePane(), side ? sideBar(side) : []), true);

const zedButton = () => Object.assign(button("Open in Zed"), {
  title: "Open this file in a new Zed window at the reviewed revision"
});

export function fixtureReview(side, dark = false, marked = 0, middleDrag = false, detail = "") {
  const first = {title: "Open the review", path: "Review.tsx", approved: true, activeStep: 0,
    steps: ["Open the publishing controls.", "Show the publish button."]};
  const second = {title: "Apply the change", path: "publish.ts", steps: ["Mark the document as published."]};
  if (detail === "source") {
    first.steps = ["Check the ready state.", "Prepare the document."];
    first.approved = false;
  }
  const files = publishing.evidence ?? [];
  const evidence = node("div", "publish-evidence",
    node("div", "evidence-heading", node("strong", "", "Other changes in this flow"),
      button("Approve selected (" + marked + ")", marked ? "marked" : ""),
      label(files.reduce((sum, item) => sum + item.changed, 0) + " changed lines shown here · 5 covered by flow cards")),
    node("div", "publish-files", files.map((file, index) => {
      const approve = Object.assign(node("input", "check"), {type: "checkbox", checked: file.approved,
        ariaLabel: "Approve " + file.path});
      return node("article", "publish-evidence-card" + (index < marked ? " marked" : ""),
        node("header", "", button(index < marked ? "●" : "○", "round"), code(file.path), approve),
        node("div", "evidence-preview", file.rows.map(row => node("pre", row.startsWith("+") ? "inserted"
          : row.startsWith("-") ? "deleted" : "", row))));
    })));
  const world = middleDrag ? "publish-world middle-drag" : "publish-world";
  const canvas = node("section", "map", mapToolbar(true), node("section", "board publish-map", node("div", world,
    node("div", "publish-connection"), node("div", "placed publish-first", mapCard(first, true)),
    detail === "connections" ? node("span", "publish-route-caption", "Publish") : [],
    node("div", "placed publish-second", mapCard(second)), evidence)));
  const diff = fixtureDiff(publishing.rows, publishing.syntax, publishing.selected);
  const inspector = node("section", "code-pane",
    node("header", "step-header",
      bar(node("strong", "grow accent", first.title), label("1 / 2"), button("↑"), button("↓")),
      heading(first.steps[0]), body("Publish the document.")),
    node("div", "bar diff-toolbar", node("code", "grow", "apps/docs-frontend/src/Review.tsx"), code("All changes"), zedButton(), button("Find"), button("Code")),
    node("section", "diff", diff),
    node("footer", "bar review-footer",
      node("small", "grow", "Line 1 · Selected step"), button("Mark file viewed"), button("✓ Box approved")));
  const selectedTab = typeof side === "string" ? side : "Chat";
  const sidebar = side ? node("aside", "sidebar",
    node("nav", "bar tabs", ["Chat", "Files", "Conversations", "Notes"].map(text => button(text, text === selectedTab ? "tab selected-tab" : "tab"))),
    fixtureSidebar(selectedTab)) : [];
  return node("main", "full-review publish-review", statusBar(true, dark), flowBar(true),
    node("div", side ? "review-workspace with-side" : "review-workspace", canvas, inspector, sidebar));
}

function fixtureDiff(rows, syntax, selected, match) {
  const syntaxByRow = Map.groupBy(syntax, span => span[1]);
  return rows.map((row, i) => {
    const pieces = [];
    const source = Array.from(row.text);
    const styles = new Array(source.length).fill("");
    for (const [kind, , rawFrom, rawTo, from = rawFrom, to = rawTo] of syntaxByRow.get(i) ?? []) {
      if (kind !== "source") styles.fill(kind, from, to);
    }
    for (let start = 0; start < source.length;) {
      let end = start + 1;
      const marked = i === match?.row && start >= match.first && start < match.last;
      while (end < source.length && styles[end] === styles[start] &&
          marked === (i === match?.row && end >= match.first && end < match.last)) end++;
      const text = source.slice(start, end).join("");
      const styled = styles[start] ? node("span", "syntax-" + styles[start], text) : text;
      pieces.push(marked ? node("mark", "diff-match", styled) : styled);
      start = end;
    }
    const style = i === selected ? "focused" : row.kind;
    return row.kind === "heading" || row.kind === "metadata"
      ? node("div", "code-line file-" + row.kind, pieces)
      : node("div", "code-line " + style, node("span", "number", row.number?.toString() ?? ""),
          node("span", "sign", row.sign), node("span", "line-source", pieces));
  });
}

export function fixtureFolders(filtered = false, dark = false, search = false, selected = folderFixture.selected) {
  const files = folderFixture.current.filter(file => !filtered || folderFixture.filtered.includes(file.index));
  const world = node("div", "publish-world folder-world");
  function place(element, x, y) {
    element.style.left = x + "px";
    element.style.top = y + "px";
    world.append(element);
  }
  function connect(parent, x, y, status) {
    if (!parent) return;
    const wire = node("span", "folder-wire status-" + status);
    wire.style.width = (x - parent.x) + "px";
    wire.style.height = (y + 13 - parent.y) + "px";
    place(wire, parent.x, parent.y);
  }
  let left = 30;
  for (const [column, entries] of Map.groupBy(files, file => file.column)) {
    place(node("strong", "folder-node", column.toUpperCase()), left, 25);
    const folders = new Map();
    let top = 74, right = left;
    for (const file of entries) {
      const parts = file.path.split("/");
      let parent, prefix = "";
      for (let depth = 0; depth < parts.length - 1; depth++) {
        prefix += "/" + parts[depth];
        if (!folders.has(prefix)) {
          const x = left + depth * 28;
          connect(parent, x, top, "");
          place(node("code", "folder-node", parts[depth]), x, top);
          folders.set(prefix, {x: x + 12, y: top + 26});
          top += 39;
        }
        parent = folders.get(prefix);
      }
      const x = left + (parts.length - 1) * 28;
      if (file.index === selected) {
        const rightEdge = (x + 390) * 0.9 + 8;
        world.style.transform = `translateX(min(0px, calc(100% - ${rightEdge}px))) scale(.9)`;
      }
      connect(parent, x, top, file.status[0]);
      place(node("article", "folder-file status-" + file.status[0] +
        (file.index === selected ? " selected" : ""),
        bar(node("code", "grow", file.status + "  " + file.title),
          Object.assign(node("input", "check"), {type: "checkbox", checked: file.approved, ariaLabel: "Mark " + file.path + " viewed"})),
        node("div", "evidence-preview", file.rows.map(row => node("pre", row.startsWith("+") ? "inserted"
          : row.startsWith("-") ? "deleted" : "", row)))), x, top);
      top += 74 + 17 * file.rows.length;
      right = Math.max(right, x + 390);
    }
    left = right + 86;
  }
  const map = node("section", "map",
    node("header", "bar map-toolbar",
      node("strong", "grow", "Folder map · " + files.filter(file => file.approved).length + " / " + files.length + " viewed"),
      button("← Back"), button("Next →"), button("−"), button("90%"), button("+"), button("Fit"), button("List"),
      button(filtered ? "Show specs" : "Hide specs")),
    node("section", "board publish-map", world));
  const focused = files.find(file => file.index === selected);
  const added = focused.status === "A";
  const rows = added ? focused.rows.map((line, i) => ({
    kind: "inserted", sign: "+", number: i + 1, text: line.slice(2)
  })) : folderFixture.code_rows;
  const inspector = node("section", "code-pane",
    node("header", "step-header", node("strong", "accent", focused.path.slice(0, focused.path.lastIndexOf("/"))), heading(focused.title)),
    node("div", "bar diff-toolbar", node("code", "grow", focused.path),
      code("+" + (added ? rows.length : folderFixture.additions) + " / −" + (added ? 0 : folderFixture.deletions)), button("Copy path"), zedButton(), button("Find"), button("Code")),
    search ? node("div", "bar diff-search",
      input("Search changed text", search === "empty" ? "no matching text" : "published"),
      label(search === "empty" ? "0 matches" : "1 / 2"),
      Object.assign(button("Previous"), {disabled: search === "empty"}),
      Object.assign(button("Next"), {disabled: search === "empty"}),
      Object.assign(button("Back"), { title: "Return to where you started searching (Esc)" })) : [],
    node("section", "diff", fixtureDiff(rows, added ? [] : folderFixture.syntax, undefined,
      search === true ? {row: 2, first: 21, last: 30} : undefined)),
    node("footer", "bar review-footer", grow(), button(focused.approved ? "Viewed" : "Mark viewed", focused.approved ? "" : "primary")));
  const toolbar = node("div", "bar flow-bar", picker("Review", "Changed files"), button("7 files"),
    grow(), button("Back to flow"), node("span", "folder-toolbar-end"));
  return node("main", "full-review publish-review folder-review", statusBar(true, dark, true), toolbar,
    node("div", "review-workspace", map, inspector));
}

export function fixtureGenerating() {
  const view = fixtureReview(false);
  const bars = view.querySelectorAll(".status-bar > .bar");
  bars[1].append(code("Generating diagrams…"));
  bars[2].append(node("span", "fixture-generation-gap"), button("Stop generation"));
  return view;
}

export function fixtureLargeDiff() {
  const view = fixtureReview(false);
  view.querySelector(".code-pane .diff").classList.add("fixture-large-diff");
  return view;
}

export function fixtureScrollableDiff() {
  const view = fixtureReview(false);
  const target = view.querySelector(".code-pane .diff");
  const source = "const publishDocument = (document) => publishWithDocuments(document, { mode: '" + "x".repeat(126) + "' });";
  const sample = Array.from({length: 85}, (_, index) => ({
    number: String(index + 1), sign: "+", kind: "inserted", text: source,
  }));
  target.replaceChildren(...fixtureDiff(sample, []), node("div", "fixture-scrollbar vertical"),
    node("div", "fixture-scrollbar horizontal"));
  target.classList.add("fixture-scrollable-diff");
  return view;
}

export function fixtureScreen(view) {
  const title = view === "dashboard" ? "Recent reviews" : view === "overview" ? "Review overview" : "Changed files";
  const detail = view === "dashboard" ? "Open a pull request or branch to start a review."
    : view === "overview" ? "origin/feature/publishing → origin/main" : "7 files in this review";
  const files = ["README.md", "apps/docs-frontend/src/Review.tsx", "libs/dbtypes/src/document.ts",
    "libs/dbtypes/src/model.spec.ts", "libs/dbtypes/src/model.ts", "pkgs/docs-shared/src/format.ts",
    "pkgs/docs-worker/src/publish.ts"];
  const actions = view === "dashboard" ? [button("origin/feature/publishing")]
    : view === "overview" ? [button("Open review", "primary")]
    : [button("Back to flow"), ...files.map(file => button(file))];
  return node("main", "full-review publish-view " + view, statusBar(true),
    node("section", "publish-home", heading(title), code(detail), node("div", "bar home-actions", actions)));
}

export function fixturePullRequestOverview(dark = false) {
  const chrome = node("section", "status-bar", commands(false, dark, "42"),
    bar(node("small", "grow revision", "Overview · Details and discussion on GitHub.")),
    bar(button("Open diff map"), button("View on GitHub")));
  const card = node("article", "pr-overview-card",
    node("strong", "pr-eyebrow", "PULL REQUEST  #42"),
    heading("Review document publishing"),
    node("strong", "pr-purpose-label", "What changes"),
    body("Let reviewers follow a document from draft to publication."),
    button("Review by flow", "primary"),
    node("strong", "pr-state", "Open · Approved"),
    node("code", "pr-branches", "feature/publishing → main"),
    node("strong", "pr-checks", "Checks: no failures"),
    node("div", "pr-statistics", node("strong", "", "7 changed files"),
      node("strong", "pr-added", "+12 added"), node("strong", "pr-removed", "−4 removed")),
    node("small", "pr-attribution", "From the PR description · Full details and discussion on GitHub"));
  return node("main", "full-review publish-view pr-overview", chrome, node("section", "pr-overview-body", card));
}

export function reviewOverlay(content, notice = false) {
  return node("div", "review-overlay-host", fullReview(),
    node("div", notice ? "screen-notice" : "screen-modal", content));
}

function fixtureSidebar(tab) {
  if (tab === "Files") return node("div", "sidebar-body",
    node("strong", "", "Changed files"), bar(input("Filter changed files"), button("Open file")),
    node("section", "file-list", ["README.md", "apps/docs-frontend/src/Review.tsx", "libs/dbtypes/src/document.ts",
      "libs/dbtypes/src/model.spec.ts", "libs/dbtypes/src/model.ts", "pkgs/docs-shared/src/format.ts",
      "pkgs/docs-worker/src/publish.ts"].map(file => node("div", "", "○  " + file))));
  if (tab === "Conversations") return node("div", "sidebar-body", node("strong", "", "Review conversations"),
    bar(node("label", "", Object.assign(node("input", ""), {type: "checkbox"}), "Show hidden"), button("Refresh")),
    node("strong", "", "Review comment"), message("Reviewer", "Can we make this condition easier to read?"),
    button("Hide thread"));
  if (tab === "Notes") return node("div", "sidebar-body", node("strong", "", "Review notes"),
    bar(button("Bold"), button("Italic"), button("Underline"), button("Save note")),
    Object.assign(node("textarea", "notes"), {value: "Check that the publication updates the document status.",
      ariaLabel: "Review notes"}));
  const table = node("table", "chat-table",
    node("tr", "", node("th", "", "Step"), node("th", "", "Result")),
    node("tr", "", node("td", "", "Open"), node("td", "", "Show the button")));
  return node("div", "sidebar-body", bar(code("Review chat · Codex ACP"), grow(), button("Copy chat")),
    node("div", "chat-reference", label("Model / effort · checked when sending"),
      code("origin/feature/publishing · apps/docs-frontend/src/Review.tsx")),
    message("You", "What changes when the document is ready?", true),
    node("article", "message", node("strong", "accent", "Agent"),
      body(node("strong", "", "The publish button"), " appears after the controls open."), table),
    node("div", "bar composer", chatComposer(), button("Send", "primary"), button("Stop")));
}

export function fixtureDialog(kind) {
  if (kind === "open-error") {
    const dialog = node("section", "fixture-dialog", heading("Couldn’t open review"),
      body("Review checkout not found. Set CODE_FLOW_REVIEW_ROOT to a separate clone of your repository."),
      bar(grow(), button("Close")));
    return node("div", "review-overlay-host", fixturePersonalPullRequests(), node("div", "screen-modal", dialog));
  }
  if (kind === "code-options") {
    const controls = node("section", "fixture-dialog fixture-code-options",
      heading("Code options"),
      node("label", "bar", "Code font size", grow(), Object.assign(input("Code font size in pixels", "18"), {type: "number", min: 8, max: 24})),
      node("label", "bar", Object.assign(node("input", ""), {type: "checkbox"}), "Use text view"),
      bar(grow(), button("Cancel"), button("Apply", "primary")));
    return node("div", "review-overlay-host", fixtureLargeDiff(), node("div", "screen-modal", controls));
  }
  if (kind === "branch-picker") {
    const controls = node("section", "fixture-dialog fixture-branch-picker",
      heading("Browse branches"), input("Find a branch"),
      body("Type part of a branch name."),
      node("div", "fixture-branch-results", node("div", "", "origin/feature/publishing")),
      bar(grow(), button("Fetch"), button("Cancel"), button("Use branch", "primary")));
    return node("div", "review-overlay-host", fixtureReview(false), node("div", "screen-modal", controls));
  }
  const underlay = fixtureReview(true);
  if (kind === "refresh") return node("div", "review-overlay-host",
    underlay, node("div", "screen-notice fixture-notice", refreshNotice()));
  const edit = kind === "edit";
  const definition = kind === "definition";
  const title = edit ? "Review proposed edit" : definition ? "publish" : "Keyboard shortcuts";
  const description = edit ? "plancraft/plancraft · #42 · feature/publishing"
    : definition ? "pkgs/docs-worker/src/publish.ts:1"
    : "← / →   Previous or next box\n↑ / ↓   Previous or next step\nCtrl + ← / →   Switch flows\nEnter / Space / V   Approve the selected box or evidence\nCtrl + click   Go to definition\nCtrl + F   Search changed text";
  const preview = definition ? node("div", "fixture-edit-diff", node("pre", "focused",
      node("span", "syntax-keyword", "export const "), node("span", "syntax-definition", "publish"),
      " = () => ", node("span", "syntax-constant", "true"), ";"))
    : node("div", "fixture-edit-diff", node("pre", "", "@@ -1 +1 @@"),
    node("pre", "deleted", "-export const publish = () => false;"),
    node("pre", "inserted", "+export const publish = () => true;"));
  return node("div", "review-overlay-host", underlay, node("div", "screen-modal",
    node("section", edit || definition ? "fixture-dialog fixture-edit" : "fixture-dialog",
      heading(title), body(description), edit || definition ? preview : [],
      bar(grow(), definition ? zedButton() : [], button(edit ? "Keep reviewing" : "Close"),
        edit ? button("Push edit", "primary") : []))));
}
export function fixturePersonalPullRequests() {
  const view = fixtureScreen("dashboard");
  const home = view.querySelector(".publish-home");
  const source = view.querySelector(".status-bar .bar");
  source.replaceWith(commands(false, false, "", true));
  view.querySelector(".revision").textContent = "";
  view.querySelector(".status-bar .bar:last-child").remove();
  home.classList.add("personal-prs");
  const search = input("Search pull requests", "");
  search.placeholder = "Title, author, branch, or description";
  const author = input("GitHub author", "");
  author.placeholder = "GitHub username";
  home.replaceChildren(
    node("header", "inbox-heading", heading("Your pull requests"), node("span", "inbox-count", "")),
    node("section", "inbox-controls",
      node("div", "inbox-search", node("label", "", "Search pull requests", search),
        node("label", "", "Sort by", picker("Sort pull requests", "Created · newest first", "Created · oldest first",
          "Review requested · newest first", "Review requested · oldest first")), button("Refresh PRs")),
      node("div", "inbox-author", author, button("Find by author"))),
    node("section", "inbox-results"));
  renderInbox(home, [...inboxEntries].reverse());
  return view;
}

export function fixtureLinkedFindings(wide = false, long = false, dark = wide) {
  const view = fixtureReview(true, dark);
  const workspace = view.querySelector(".review-workspace");
  if (wide) workspace.classList.add("wide-findings");
  const sidebar = view.querySelector(".sidebar");
  const source = view.querySelector(".status-bar .bar");
  source.replaceWith(commands(false, dark, "42"));
  const flow = view.querySelector(".flow-bar");
  const choices = picker("Flow", "Prepare the draft", "Confirm publication");
  choices.selectedIndex = 1;
  flow.querySelector("select").replaceWith(choices);
  flow.prepend(node("strong", "", "Flow 2 of 2"));
  const fileCount = [...flow.querySelectorAll("button")].find(b => b.textContent.endsWith(" files"));
  if (fileCount) fileCount.textContent = "1 file";
  view.querySelector(".publish-first").replaceChildren(mapCard({
    title: "Confirm publication", path: "publish.ts", activeStep: 0, steps: ["Apply the change"],
  }, true));
  const sample = long ? longFinding : {title: "Keep the draft after failed publication.", detail: "A failed publish can discard the draft."};
  const finding = button(sample.title + " →", "map-finding");
  view.querySelector(".publish-first .card").append(finding);
  view.querySelector(".publish-second").remove();
  view.querySelector(".publish-connection").remove();
  view.querySelector(".step-header h1").textContent = "Apply the change";
  view.querySelector(".step-header strong").textContent = "Confirm publication";
  view.querySelector(".diff-toolbar code").textContent = "pkgs/docs-worker/src/publish.ts";
  const note = node("div", "flow-notice", long ? longFinding.flow : "The worker records publication.");
  workspace.before(note);
  sidebar.querySelectorAll(".message").forEach(message => message.remove());
  const context = sidebar.querySelector(".chat-reference");
  context.querySelector("code").textContent = "PR #42 · pkgs/docs-worker/src/publish.ts";
  const threads = picker("Chat thread", "General PR chat", "1. " + sample.title);
  threads.className = "grow";
  threads.style.minWidth = "0";
  threads.style.width = "0";
  sidebar.querySelector(".sidebar-body .bar code").replaceWith(threads);
  context.after(node("section", "review-findings",
    node("strong", "", "Automatic PR review"),
    ...(long ? [node("span", "finding-priority", "Medium priority · P2")] : []),
    button(sample.title.replace(/^\[P2\] /, "") + " →", "finding-link"),
    body(sample.detail), label("Reviewed fixture.")));
  threads.onchange = () => {
    sidebar.querySelector(".review-findings strong").textContent =
      threads.selectedIndex ? "Finding 1" : "Automatic PR review";
  };
  view.querySelector(".finding-link").setAttribute("aria-current", "true");
  return view;
}
export function fixturePullRequestListState(state) {
  const view = fixturePersonalPullRequests();
  const home = view.querySelector(".publish-home");
  if (state === "loading") {
    home.querySelector(".inbox-results").replaceChildren(
      node("section", "inbox-loading", node("strong", "", "Getting your reviews from GitHub"),
        body("Looking for review requests, assignments and your own pull requests."),
        ...Array.from({length: 3}, () => node("div", "inbox-placeholder", node("i"), node("i"), node("i")))));
    home.querySelector(".inbox-count").textContent = "";
  }
  if (state === "filtered") {
    const field = home.querySelector('input[aria-label="Search pull requests"]');
    const entries = Array.from({length: 427}, (_, i) => ({
      ...inboxEntries[0], id: 1000 + i, stack: null,
      title: (i < 70 ? "SDF export " : "Draft export ") + (i + 1),
    }));
    const filter = () => {
      renderInbox(home, entries.filter(pr => [pr.title, pr.author, pr.branch, pr.id].some(
        value => String(value).toLowerCase().includes(field.value.toLowerCase()))));
      home.scrollTop = 0;
      home.querySelector(".inbox-results").scrollTop = 0;
    };
    field.addEventListener("input", filter);
    field.value = "sdf";
    filter();
  }
  if (state === "partial") {
    renderInbox(home, inboxEntries.map(pr => ({...pr, stack: null, requested: "Pending", branch: "", summary: ""})));
    home.querySelector(".inbox-count").textContent = inboxEntries.length + " found · Loading branches, stacks and review dates";
  }
  if (state === "summarizing") renderInbox(home, [...inboxEntries].reverse().map((pr, index) =>
    index === 0 ? {...pr, summary: ""} : pr));
  if (state === "no-match" || state === "sign-in") {
    const signIn = state === "sign-in";
    renderInbox(home, []);
    home.querySelector(".inbox-results").append(node("section", "review-empty",
      node("strong", "", signIn ? "Sign in to GitHub" : "No results for “missing branch”"),
      body(signIn ? "Run gh auth login, then select Refresh PRs." : "Try another search or clear the filter.")));
    home.querySelector('input[aria-label="Search pull requests"]').value = signIn ? "" : "missing branch";
  }
  if (state === "author") {
    home.querySelector("h1").textContent = "Pull requests by alex";
    home.querySelector('input[aria-label="GitHub author"]').value = "alex";
    home.querySelector(".inbox-author").append(button("Your PRs"));
    home.querySelector('select[aria-label="Sort pull requests"]').selectedIndex = 1;
    renderInbox(home, inboxEntries.filter(pr => pr.author === "alex"));
  }
  return view;
}

export function fixtureReviewPlan(dark = false) {
  const view = fixturePullRequestOverview(dark);
  const card = view.querySelector(".pr-overview-card");
  const purpose = card.querySelector(".pr-purpose-label");
  purpose.textContent = "What changes";
  const outcome = card.querySelector("p");
  outcome.textContent =
    "Reviewers can check a prepared draft and then publish it. For example, a reviewer can check the display name before confirming publication.";
  card.querySelector("h1").after(purpose, outcome);
  card.querySelector(".pr-attribution").before(
    node("div", "pr-journey", ...["Draft prepared", "Reviewer checks it", "Worker records publication"]
      .map(stage => node("span", "", stage))),
    node("section", "pr-flow-plan",
      node("strong", "", "Flows you’ll review"),
      node("ol", "",
        node("li", "", node("strong", "", "Prepare the draft"), body("Builds the draft preview so the reviewer can check the document.")),
        node("li", "", node("strong", "", "Confirm publication"), body("Saves the document as published after the reviewer confirms.")))));
  card.querySelector(".pr-attribution").textContent = "Full details and discussion on GitHub";
  return view;
}

export function fixtureFlowGenerationState(state) {
  const view = state === "ready" ? fixtureReview(false) : fixtureReviewPlan();
  const trigger = state === "ready" ? view.querySelector(".review-workspace") : view.querySelector(".pr-overview-body");
  const notice = state === "ready"
    ? "00:41 · 1 of 2 flows ready · Preparing Confirm publication · Codex ACP · Effort medium"
    : state === "fallback" ? "01:00 · Source available · Detailed flows are still being prepared. Open diff map to review now."
    : state === "resume" ? "Resuming saved flows · Keeping completed diagrams and preparing the remaining paths."
    : "01:00 · Flow generation stopped. Prepared flows and the diff map are available.";
  trigger.before(node("div", "flow-notice", notice));
  return view;
}
function inboxTone(status) {
  return ({"You approved": "Approved", Approved: "Approved", Merged: "Merged",
    "Review requested": "Review", "Review required": "Review",
    "New commits since approval": "Changed", "Changes requested": "Blocked",
    "You requested changes": "Blocked"})[status] ?? "";
}

export function inboxOpenActions() {
  const view = fixturePersonalPullRequests();
  const home = view.querySelector(".publish-home");
  renderInbox(home, inboxEntries.filter(pr => pr.id === 42));
  const card = home.querySelector(".inbox-card");
  card.tabIndex = 0;
  const open = () => view.replaceWith(fixturePullRequestOverview());
  card.querySelector("button").onclick = open;
  card.ondblclick = open;
  card.onkeydown = e => { if (e.key === "Enter") open(); };
  return view;
}

function renderInbox(home, entries) {
  home.querySelector(".inbox-count").textContent = entries.length + (entries.length === 1 ? " pull request" : " pull requests");
  const groups = Map.groupBy(entries, pr => pr.stack ?? pr.id);
  const items = Array.from(groups, ([id, group]) => {
    const ordered = [...group].sort((a, b) => a.position - b.position);
    const cards = ordered.map(pr => node("article", "inbox-card tone-" + inboxTone(pr.review_status),
      node("div", "inbox-copy",
        node("h2", "", button(pr.title), node("span", "inbox-number", "#" + pr.id)),
        node("p", pr.summary ? "inbox-summary" : "inbox-pending", pr.summary || "Summary pending"),
        node("div", "inbox-meta", ...(pr.review_status ? [node("strong", "inbox-state", pr.review_status)] : []), node("strong", "", "@" + pr.author), code(pr.branch))),
      node("dl", "inbox-dates",
        node("div", "", node("dt", "", "Created"), node("dd", "", pr.created)),
        node("div", "", node("dt", "", "Review requested"), node("dd", "", pr.requested || "—")))));
    if (!group[0].stack) return cards[0];
    const goal = group.find(pr => pr.stackGoal)?.stackGoal ?? inboxEntries.find(pr => pr.stack === id && pr.stackGoal)?.stackGoal;
    return node("section", "inbox-stack",
      node("header", "", node("strong", "", "Stack #" + id), node("span", "", group.length + " pull requests")),
      ...(goal ? [node("p", "stack-goal", node("strong", "", "Stack goal · AI"), goal)] : []),
      node("ol", "", ordered.map((pr, index) => node("li", "",
        node("span", "inbox-position", String(pr.position)), cards[index]))));
  });
  home.querySelector(".inbox-results").replaceChildren(...items);
}

export function fixtureDarkStack(refresh = false) {
  const view = fixturePersonalPullRequests();
  renderInbox(view.querySelector(".publish-home"), stackEntries.map((entry, index) => ({
    ...inboxEntries[0], ...entry, stack: 17, position: index + 1,
  })));
  view.querySelector(".inbox-count").textContent = refresh
    ? "Checking GitHub for new reviews and merges" : "4 pull requests  ·  Updated 10:34:12";
  return view;
}

export function fixtureReviewInboxWithStacks(filter = false) {
  const view = fixturePersonalPullRequests();
  const home = view.querySelector(".publish-home");
  renderInbox(home, filter ? inboxEntries.filter(pr => pr.author === "alex") : [...inboxEntries].reverse());
  if (filter) {
    home.querySelector('input[aria-label="Search pull requests"]').value = "alex";
    home.querySelector('select[aria-label="Sort pull requests"]').selectedIndex = 3;
  }
  return view;
}
export function fixtureFlowPreview(state = "setup") {
  const title = state === "ready" ? "Preview evidence" : "Find preview setup";
  const content = node("section", "fixture-dialog preview-evidence-dialog",
    heading(title), body("Confirm publication"),
    node("dl", "preview-settings", node("dt", "", "Workspace"), node("dd", "", "Publishing sandbox"),
      node("dt", "", "Country"), node("dd", "", "Germany"),
      node("dt", "", "Feature flags"), node("dd", "", "Document publishing"),
      node("dt", "", "Test data"), node("dd", "", "Draft document with a display name")),
    state === "ready"
      ? node("figure", "preview-evidence-frame", node("strong", "", "Before you publish"),
          body("Check the draft name and confirm publication."),
          button("Publish document", "primary"), node("figcaption", "", "Fixture preview · Publishing sandbox"))
      : body("Use the configured preview session or sign in to capture this flow."),
    bar(grow(), button("Close"), state === "ready" ? [] : button("Capture preview", "primary")));
  return reviewOverlay(content);
}

export function sharedCalls(zoom = 1) {
  const view = node("div", "return-lanes");
  const frame = node("div", "lane-frame", view);
  Object.assign(frame.style, {width: "920px", height: "510px", overflow: "hidden"});
  Object.assign(view.style, {width: "3300px", height: "510px", transformOrigin: "top left", transform: "scale(" + zoom + ")"});
  const place = (left, top, child) => {
    const item = node("div", "placed", child);
    Object.assign(item.style, {left: left + "px", top: top + "px"});
    view.append(item);
  };
  const top = calls.targetTop;
  calls.callers.forEach((title, i) => {
    const same = i === calls.callers.length - 1;
    const x = 20 + (same ? 2 : i) * 462;
    place(x, same ? top : 20, mapCard({title, path: "Invoice.tsx",
      steps: ["Call the shared formatter.", ...Array(i % 4).fill("Display the deduction.")]}));
    const rail = node("div", "");
    Object.assign(rail.style, {borderRight: "2px solid var(--cf-connection)", width: "17px",
      height: (same ? 100 : top - 120) + "px", [same ? "borderBottom" : "borderTop"]: "2px solid var(--cf-connection)"});
    place(x + 390, same ? top - 28 : 92, rail);
  });
  const bus = node("div", "call-bus", node("span", "", calls.caption));
  place(215, top - 28, bus);
  place(20, top, mapCard({title: calls.caption, path: "deductions.ts", steps: ["Choose the deduction name."]}));
  return frame;
}

export function returnLanes(zoom = 1, dense = false) {
  const width = dense ? lanes.neighbor.width : lanes.width;
  const view = node("div", "return-lanes");
  Object.assign(view.style, {width: width + "px", height: lanes.height + "px"});
  lanes.cards.forEach((card, i) => {
    const placed = node("div", "placed", mapCard({...card, activeStep: 0}, !i));
    Object.assign(placed.style, {left: "20px", top: lanes.tops[i] + "px"});
    view.append(placed);
    if (!i) return;
    const top = lanes.tops[0] + 30 + (lanes.cards.length - 1 - i) * 36;
    const wire = node("div", "placed return-wire", node("span", "", card.caption));
    Object.assign(wire.style, {top: top + "px", width: 10 + i * 10 + "px",
      height: lanes.tops[i] + 32 - top + "px"});
    view.append(wire);
  });
  if (dense) {
    const next = node("div", "placed", mapCard(lanes.neighbor));
    Object.assign(next.style, {left: lanes.neighbor.reservedLeft + "px", top: lanes.tops[0] + "px"});
    view.append(next);
  }
  view.style.transformOrigin = "top left";
  view.style.transform = "scale(" + zoom + ")";
  const frame = node("div", "lane-frame", view);
  Object.assign(frame.style, {width: width + "px", height: lanes.height + "px"});
  return frame;
}

export function reviewGoals(expanded = false) {
  const view = node("section", "review-goals",
    node("strong", "", "Flows you’ll review"),
    body(goalFlows.filter(f => f.ready).length + " of " + goalFlows.length + " flows ready"));
  for (const flow of goalFlows) {
    const group = node("details", "", node("summary", "", flow.paths.length +
      (flow.paths.length === 1 ? " path" : " paths")),
      ...(flow.description ? [body(flow.description)] : []), ...flow.paths.map(path => body(path)));
    group.open = expanded && flow === goalFlows[0];
    view.append(node("div", "goal-row", flow.ready ? button(flow.title, "goal-link") :
      node("strong", "pending-goal", flow.title + "  \u00b7  Pending"), group));
  }
  return view;
}

// The second diagram finished first. Keep its saved source selected and its planned number.
export function fixtureRecoveredOrder(first = false) {
  const view = fixtureLinkedFindings();
  if (first) {
    const bar = view.querySelector(".flow-bar");
    view.querySelector(".finding-link").removeAttribute("aria-current");
    bar.querySelector("select").selectedIndex = 0;
    bar.querySelector("strong").textContent = "Flow 1 of 2";
    view.querySelector(".publish-first").replaceChildren(mapCard({
      title: "Prepare the draft", path: "Review.tsx", activeStep: 0, steps: ["Apply the change"],
    }, true));
    view.querySelector(".step-header strong").textContent = "Prepare the draft";
    view.querySelector(".diff-toolbar code").textContent = "apps/docs-frontend/src/Review.tsx";
    view.querySelector(".chat-reference code").textContent = "PR #42 \u00b7 apps/docs-frontend/src/Review.tsx";
    view.querySelector(".flow-notice").textContent = "The reviewer checks the draft.";
  }
  return view;
}

function overviewJourneys(journeys) {
  return node("section", "data-routes", node("h2", "", "How the data moves"),
    ...journeys.map(route => node("section", "data-route",
      node("strong", "accent", route.name),
      route.definition ? Object.assign(code(route.definition.file.split("/").pop() + "  " +
        (route.definition.side === "base" ? "Base " : "") + "L" + route.definition.line),
        {className:"route-definition", title:route.definition.file}) : [], body(route.change),
      node("div", "route-stages", ...route.steps.map((step, index) =>
        node("div", "route-stage", node("strong", "accent", (index ? "\u2192  " : "") + "0" + (index + 1)),
          node("span", "", step.show),
          Object.assign(code(step.file.split("/").pop() + "  " + (step.side === "base" ? "Base " : "") + "L" + step.line),
            {title: step.file})))))));
}

export function longReviewPlan(dark = false) {
  const view = fixturePullRequestOverview(dark);
  const card = view.querySelector(".pr-overview-card");
  view.querySelector(".status-bar .bar:last-child").append(button("Stop generation"));
  view.querySelector(".pr-overview-body").before(node("div", "flow-notice",
    "00:02 \u00b7 Tracing Correct or cancel an invoice \u00b7 Review model \u00b7 Effort medium \u00b7 Receiving output \u00b7 Codex ACP"));
  card.querySelector("h1").textContent = "Calculate named deductions before VAT on German invoices";
  card.querySelector("p").textContent = longOverview.what;
  card.querySelector(".primary").before(overviewJourneys(longOverview.journeys));
  card.querySelector(".primary").after(
    ...longOverview.paths.map(path => node("div", "overview-example",
      node("strong", "", path.from), node("span", "", path.to))), reviewGoals(),
    ...[["Who", "who"], ["Where", "where_changed"], ["How", "how"]].map(([label, key]) =>
      node("div", "overview-example", node("strong", "", label), node("span", "", longOverview[key]))),
    node("ul", "overview-notes", ...longOverview.details.map(text => node("li", "", text))));
  card.querySelector(".pr-branches").textContent = "deduction-rules \u2192 main";
  ["47 changed files", "+1,231 added", "\u221277 removed"].forEach((value,i) =>
    card.querySelector(".pr-statistics").children[i].textContent = value);
  card.querySelector(".pr-attribution").textContent = "Full details and discussion on GitHub";
  return view;
}

// Column order in the map is 0, 2, 4, 1, 3, 5.
export function fixtureEvidenceAdvance(advanced) {
  const view = fixtureReview(false);
  const cards = view.querySelectorAll(".publish-evidence-card");
  const index = advanced ? 2 : 0;
  cards[0].querySelector(".check").checked = advanced;
  cards[index].classList.add("current-evidence");
  view.querySelector(".publish-first .card").classList.remove("selected");
  view.querySelector(".publish-first .active").classList.remove("active");
  view.querySelector(".publish-second .check").checked = true;
  view.querySelector(".publish-second .card").classList.add("checked");
  view.querySelector(".progress").replaceWith(progress(2, 2));
  const file = publishing.evidence[index];
  const name = file.path.split("/").at(-1);
  view.querySelector(".step-header").replaceChildren(node("strong", "accent", name), heading(name));
  view.querySelector(".diff-toolbar code").textContent = file.path;
  view.querySelector(".review-footer").replaceChildren(grow(), button("Mark file viewed"), button("Approve changes", "primary"));
  // The actual evidence row, including a deletion, is the source target.
  const start = publishing.rows.findIndex(row => row.kind === "heading" && row.text === file.path);
  const target = publishing.rows.findIndex((row, i) => i > start && ["deleted","inserted"].includes(row.kind));
  view.querySelector(".diff").replaceChildren(...fixtureDiff(publishing.rows, publishing.syntax, target));
  return view;
}

export function streamingChat(scrolled = false, stopped = false, sending = false) {
  const view = fixtureReview(true);
  if (!view.querySelector(".publish-second").textContent.includes(chatTurn.nextFile))
    throw new Error("Streaming Chat requires the next review file");
  view.querySelector(".publish-first .check").checked = false;
  view.querySelector(".publish-first .card").classList.remove("checked");
  view.querySelector(".progress").replaceWith(progress(0, 2));
  view.querySelector(".review-footer button:last-child").textContent = "Approve box";
  const pane = view.querySelector(".sidebar-body");
  const reference = pane.querySelector(".chat-reference");
  reference.querySelector("code").textContent = "Review.tsx \u00b7 head L2";
  reference.querySelector("small").textContent = chatTurn.model + " / " + chatTurn.effort + " \u00b7 Receiving reply";

  pane.querySelectorAll(".message").forEach(row => row.remove());
  if (sending) reference.querySelector("small").textContent = "Sending question...";
  if (stopped) reference.querySelector("small").textContent = "Stopped.";
  const history = node("div", "chat-history",
    message("You \u00b7 Review.tsx \u00b7 head L2", chatTurn.question, true),
    sending ? [] : message("Agent", stopped ? chatTurn.first + "\n[Incomplete] Stopped." :
      scrolled ? [chatTurn.first, ...Array(14).fill(chatTurn.detail)].join("\n\n") : chatTurn.first));
  reference.after(history);
  pane.querySelector(".composer .primary").disabled = !stopped;
  pane.querySelector(".composer button:last-child").disabled = stopped;
  return view;
}

export function longAttachment() {
  const view = streamingChat(true);
  const history = view.querySelector(".chat-history");
  history.replaceChildren(...Array.from({ length: 10 }, () => message("Agent", chatTurn.detail)),
    message(chatTurn.longTitle, chatTurn.longQuestion, true), message("Agent", chatTurn.first));
  view.querySelector(".chat-reference code").textContent = chatTurn.longTitle.slice(6);
  requestAnimationFrame(() => { history.scrollTop = history.scrollHeight; });
  return view;
}

export function pastedChat() {
  const view = streamingChat();
  view.querySelector(".composer textarea").value = chatTurn.excerpt;
  return view;
}

export function chatSendTransition(sent) {
  const view = longAttachment();
  const history = view.querySelector(".chat-history");
  const composer = view.querySelector(".composer");
  composer.querySelector("textarea").value = sent ? "" : chatTurn.question;
  composer.querySelector(".primary").disabled = sent;
  composer.querySelector("button:last-child").disabled = !sent;
  view.querySelector(".chat-reference small").textContent = sent ? "Sending question..." : "Ready";
  if (sent) history.append(message("You \u00b7 Review.tsx \u00b7 head L2", chatTurn.question, true));
  return view;
}

export function searchReturn() {
  const view = fixtureReview(false);
  const search = fixtureFolders(false, false, true).querySelector(".diff-search");
  view.querySelector(".diff").before(search);
  const row = publishing.rows.findIndex(line => line.text.includes('"published"'));
  const first = publishing.rows[row].text.indexOf("published");
  view.querySelector(".diff").replaceChildren(...fixtureDiff(publishing.rows, publishing.syntax, -1,
    { row, first, last: first + 9 }));
  view.querySelector(".diff-toolbar code").textContent = "libs/dbtypes/src/document.ts";
  view.querySelector(".review-footer small").textContent = "Search result";
  view.querySelectorAll(".review-footer button").forEach(button => button.disabled = true);
  requestAnimationFrame(() => view.querySelector(".diff-match")?.scrollIntoView({block: "center"}));
  const back = view.querySelector(".diff-search button:last-child");
  const restore = () => {
    const review = fixtureReview(false);
    view.replaceWith(review);
    review.querySelector(".map").tabIndex = -1;
    review.querySelector(".map").focus();
  };
  back.onclick = restore;
  view.onkeydown = event => { if (event.key === "Escape") restore(); };
  requestAnimationFrame(() => view.querySelector(".diff-search input").focus());
  return view;
}

export function sourceOutsideDiff() {
  const view = fixtureReview(false, true, 0, false, "source");
  const path = "apps/docs-frontend/src/Review.tsx";
  const lines = [
    "export function prepareReview(document) {", "  return prepareModel(document);", "}",
    "export const reviewStates = [", '  "new",', '  "ready",', '  "done",', "];",
    "export function confirmReview(document) {", "  return publishRpc(document);", "}",
    "export const reviewActions = [", '  "prepare",', '  "confirm",', '  "cancel",', "];", "",
    'export const confirmationLabel = "Publish";'
  ];
  const rows = [{kind:"heading", text:path + " · Head source"},
    ...lines.map((text, i) => ({text, number:i+1, kind:"context", sign:" "}))];
  const syntax = lines.flatMap((line, i) =>
    Array.from(line.matchAll(/"[^"]*"|\b(export|const|function|return)\b/g), hit =>
      [hit[1] ? "keyword" : "string", i + 1, hit.index, hit.index + hit[0].length]));
  view.querySelector(".code-pane .diff").replaceChildren(...fixtureDiff(rows, syntax, 6));
  view.querySelector(".review-footer small").textContent = "Head L6 · Source context";
  view.querySelector(".review-footer button:last-child").textContent = "Approve box";
  return view;
}

export function methodDefinition() {
  const view = fixtureDialog("definition");
  const dialog = view.querySelector(".fixture-dialog");
  dialog.children[0].textContent = "prepareModel";
  dialog.children[1].textContent = "libs/dbtypes/src/model.ts:39";
  dialog.querySelector(".fixture-edit-diff").replaceChildren(
    node("pre", "syntax-comment", "// Prepare a preview for the editor"),
    node("pre", "focused", node("span", "syntax-keyword", "export "),
      node("span", "syntax-definition", "function prepareModel"), "(document) {"),
    node("pre", "", "  ", node("span", "syntax-keyword", "return "), node("span", "syntax-call", "format"),
      "(document.name ?? ", node("span", "syntax-string", '"Draft"'), ");\n}"));
  return view;
}

export function identifierReview(jump = false) {
  const view = fixtureReview(false, false, 0, false, "source");
  const target = "libs/dbtypes/src/model.ts";
  const name = "prepareModel";
  const rows = [
    ["heading", "", "apps/docs-frontend/src/Review.tsx"],
    ["inserted", 2, "  return prepareModel(document);"],
    ["heading", "", target],
    ["inserted", 39, "export function prepareModel(document) {"],
    ["inserted", 40, '  return format(document.name ?? "Draft");'],
    ["inserted", 41, "}"]
  ].map(([kind, number, text]) => ({kind, number, text, sign: "+"}));
  const diff = view.querySelector(".diff");
  diff.replaceChildren(...fixtureDiff(rows, [], -1));
  for (const source of diff.querySelectorAll(".line-source")) {
    if (!source.textContent.includes(name)) continue;
    const [before, after] = source.textContent.split(name);
    source.replaceChildren(before, node("mark", "diff-match", name), after);
  }
  if (jump) {
    const search = fixtureFolders(false, false, true).querySelector(".diff-search");
    search.querySelector("input").value = name;
    search.querySelector("small").textContent = "2 / 2";
    diff.before(search);
    view.querySelector(".diff-toolbar code").textContent = target;
    view.querySelector(".review-footer small").textContent = "Definition at line 39";
    view.querySelectorAll(".review-footer button").forEach(button => button.disabled = true);
  }
  diff.querySelectorAll("mark")[jump ? 1 : 0].style.outline = "2px solid var(--cf-accent)";
  return view;
}

export function findingThread() {
  const view = fixtureLinkedFindings();
  const threads = view.querySelector(".sidebar select");
  threads.selectedIndex = 1;
  threads.onchange();
  return view;
}
