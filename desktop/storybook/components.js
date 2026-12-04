import tokens from "./tokens.json";
import publishing from "./publish-review.fixture.json";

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
const body = text => node("p", "", text);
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
export const statusBar = (fixture = false, dark = false) => node("section", "status-bar", bar(
  fixture ? picker("Review source", "Branch", "Pull request") : picker("Review source", "Pull request", "Branch"),
  fixture ? [input("Branch", "origin/feature/publishing"), Object.assign(input("Base branch", "origin/main"), {className:"base-ref"})] : input("Pull request", "27698"),
  button("Home"), button("Refresh"), Object.assign(button("◫"), {ariaLabel: "Toggle review sidebar"}), button("?")),
  bar(node("small", "grow revision", fixture ? "7 files · 83892e14a6 → 8f6a172933 · Flow diagrams"
      : "24 files · 11de6b089b → 2bb16eb762 · Flow diagrams"),
    node("label", "theme", Object.assign(node("input", ""), {type: "checkbox", checked: !dark}), "Light mode")),
  bar(button("Back to overview"), fixture ? [] : button("View on GitHub")));
export function progress(done = 3, total = 9) {
  return node("section", "progress", node("strong", "", (total - done) + (total - done === 1 ? " box left" : " boxes left")),
    label(done + "/" + total), Object.assign(node("progress", ""), {max: total, value: done}));
}
export const flowBar = (fixture = false) => node("div", "bar flow-bar", fixture ? [] : node("strong", "", "Flow 2 of 6"),
  picker("Flow", fixture ? "Publish the document" : "Open the PDF preview from a draft invoice"), fixture ? [] : button("Next flow →"),
  button(fixture ? "7 files" : "11 files"),
  grow(), fixture ? progress(1, 2) : progress(), button("Back to folders"), button("Flow details"));
export const mapToolbar = (fixture = false) => node("header", "bar map-toolbar", node("strong", "grow", "Flow map"),
  button("← Back"), button("Next →"), button("−"), button(fixture ? "100%" : "90%"), button("+"), button("Fit"),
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
const message = (role, text, author = false) => node("article", author ? "message author" : "message",
  node("strong", "accent", role), body(text));
export function sideBar(tab = "Chat") {
  const sections = {
    Chat: () => [bar(code("Review chat · Codex ACP"), grow(), button("Copy chat")),
      message("You", "Why do we round the running total?", true),
      message("Agent", "Rounding the running total lets each VAT group get its share while keeping the final sum exact."),
      node("div", "bar composer", Object.assign(input("Chat message"), {placeholder: "Ask a question or request a change…"}),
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

export function fixtureReview(side, dark = false) {
  const first = {title: "Open the review", path: "Review.tsx", approved: true, activeStep: 0,
    steps: ["Open the publishing controls.", "Show the publish button."]};
  const second = {title: "Apply the change", path: "publish.ts", steps: ["Mark the document as published."]};
  const file = (name, left, top) => Object.assign(node("div", "placed", mapCard({title: name, path: name, steps: []})),
    {style: "left:" + left + "px;top:" + top + "px"});
  const canvas = node("section", "map", mapToolbar(true), node("section", "board publish-map",
    node("div", "publish-connection"), node("div", "placed publish-first", mapCard(first, true)),
    node("div", "placed publish-second", mapCard(second)),
    file("README.md", 542, 22), file("document.ts", 542, 162),
    file("model.ts", 542, 302), file("publish.ts", 542, 442)));
  const syntaxByRow = Map.groupBy(publishing.syntax, span => span[1]);
  const diff = publishing.rows.map((row, i) => {
    const pieces = [];
    let last = 0;
    const source = Array.from(row.text);
    for (const [kind, , from, to] of syntaxByRow.get(i) ?? []) {
      pieces.push(source.slice(last, from).join(""));
      pieces.push(node("span", "syntax-" + kind, source.slice(from, to).join("")));
      last = to;
    }
    pieces.push(source.slice(last).join(""));
    const style = i === publishing.selected ? "focused" : row.kind;
    return row.kind === "heading" || row.kind === "metadata"
      ? node("div", "code-line file-" + row.kind, pieces)
      : node("div", "code-line " + style, node("span", "number", row.number?.toString() ?? ""),
          node("span", "sign", row.sign), pieces);
  });
  const inspector = node("section", "code-pane",
    node("header", "step-header",
      bar(node("strong", "grow accent", first.title), label("1 / 2"), button("↑"), button("↓")),
      heading(first.steps[0]), body("Publish the document.")),
    node("div", "bar diff-toolbar", node("code", "grow", "apps/docs-frontend/src/Review.tsx"), button("Code")),
    node("section", "diff", diff),
    node("footer", "bar review-footer",
      node("small", "grow", "Line 1 · Selected step"), button("Mark file viewed"), button("✓ Box approved")));
  const sidebar = side ? node("aside", "sidebar",
    node("nav", "bar tabs", ["Chat", "Files", "Conversations", "Notes"].map(text => button(text, text === "Chat" ? "tab selected-tab" : "tab"))),
    node("div", "sidebar-body", bar(code("Review chat · Codex ACP"), grow(), button("Copy chat")),
      label("Model / effort · checked when sending"), code("origin/feature/publishing · apps/docs-frontend/src/Review.tsx"),
      node("div", "bar composer", input("Chat message"), button("Send", "primary"), button("Stop")))) : [];
  return node("main", "full-review publish-review", statusBar(true, dark), flowBar(true),
    node("div", side ? "review-workspace with-side" : "review-workspace", canvas, inspector, sidebar));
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

export function reviewOverlay(content, notice = false) {
  return node("div", "review-overlay-host", fullReview(),
    node("div", notice ? "screen-notice" : "screen-modal", content));
}
