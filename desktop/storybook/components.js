import tokens from "./tokens.json";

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
const bar = (...items) => node("div", "bar", items);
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
export const statusBar = () => node("section", "status-bar", bar(
  picker("Review source", "Pull request", "Branch"), input("Pull request", "27698"),
  button("Home"), button("Refresh"), button("Sidebar"), button("?")),
  label("24 files · 11de6b089b → 2bb16eb762 · Flow diagrams"),
  bar(button("Back to overview"), button("View on GitHub")));
export function progress(done = 3, total = 9) {
  return node("section", "progress", node("strong", "", (total - done) + " boxes left"),
    label(done + "/" + total), Object.assign(node("progress", ""), {max: total, value: done}));
}
export const flowBar = () => node("div", "bar flow-bar", node("strong", "", "Flow 2 of 6"),
  picker("Flow", "Open the PDF preview from a draft invoice"), button("Next flow →"), button("11 files"),
  grow(), progress(), button("Back to folders"), button("Flow details"));
export const mapToolbar = () => node("header", "bar map-toolbar", node("strong", "grow", "Flow map"),
  button("← Back"), button("Next →"), button("−"), button("90%"), button("+"), button("Fit"));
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
export const fullReview = (side = null) => node("main", "full-review", statusBar(), flowBar(),
  node("div", side ? "review-workspace with-side" : "review-workspace", mapScene(), codePane(), side ? sideBar(side) : []));
