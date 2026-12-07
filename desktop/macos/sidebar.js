function markdownRuns(runs) {
  return runs.map(({text, style}) => {
    let output = text;
    if (style & 8) output = code(output);
    if (style & 4) output = node("s", "", output);
    if (style & 2) output = node("em", "", output);
    if (style & 1) output = node("strong", "", output);
    return output;
  });
}

function markdownBlocks(message) {
  if (!message.blocks?.length) return body(message.text);
  return message.blocks.map(block => {
    if (block.kind === "table") {
      return node("table", "chat-table", block.table.map((row, index) =>
        node("tr", "", row.map(cell => node(index ? "td" : "th", "", markdownRuns(cell))))));
    }
    const tag = {heading:"h3", code:"pre", quote:"blockquote"}[block.kind] ?? "p";
    return node(tag, "", markdownRuns(block.runs));
  });
}

function rebaseNoteSpans(spans, before, after) {
  const previous = Array.from(before);
  const next = Array.from(after);
  let start = 0;
  let end = previous.length;
  let nextEnd = next.length;
  while (start < end && start < nextEnd && previous[start] === next[start]) start++;
  while (end > start && nextEnd > start && previous[end - 1] === next[nextEnd - 1]) {
    end--;
    nextEnd--;
  }
  const shift = nextEnd - end;
  return spans.flatMap(([kind, from, to]) => {
    const mappedFrom = from >= end ? from + shift : Math.min(from, start);
    const mappedTo = to <= start ? to : to >= end ? to + shift : start;
    return mappedFrom < mappedTo ? [[kind, mappedFrom, mappedTo]] : [];
  });
}

function notePreview(text, spans) {
  const characters = Array.from(text);
  const boundaries = [0, ...new Set(spans.flatMap(span => span.slice(1))), characters.length].sort((a,b) => a - b);
  return node("div", "note-preview", boundaries.slice(0, -1).map((from, index) => {
    const to = boundaries[index + 1];
    let segment = characters.slice(from, to).join("");
    for (const [kind, start, end] of spans) {
      if (start <= from && end >= to) segment = node({bold:"strong", italic:"em", underline:"u"}[kind], "", segment);
    }
    return segment;
  }));
}

function sidebarLive() {
  const tab = state.sidebar;
  const data = state.panels.get(tab);
  const tabs = ["Chat", "Files", "Conversations", "Notes"].map(name =>
    action(name, () => showSidebar(name), "tab" + (name === tab ? " selected-tab" : "")));
  const content = {Chat: chatSidebar, Files: filesSidebar, Conversations: threadsSidebar, Notes: notesSidebar}[tab](data);
  return node("aside", "sidebar", node("nav", "bar tabs", tabs), node("div", "sidebar-body", content));
}

function filesSidebar() {
  const filter = input("Filter changed files", state.fileFilter ?? "");
  const selected = state.board.selected;
  const matching = () => state.board.items.flatMap((item, index) => {
    if (item.kind !== "file" || !item.path.toLowerCase().includes(filter.value.toLowerCase())) return [];
    return [Object.assign(action((item.approved ? "✓  " : "○  ") + item.path, () => select(index),
      index === selected ? "file-row active" : "file-row"), {ariaLabel:item.path})];
  });
  const list = node("section", "file-list", matching());
  filter.oninput = () => {
    state.fileFilter = filter.value;
    list.replaceChildren(...matching());
  };
  filter.onkeydown = event => {
    if (event.key === "Enter") list.firstElementChild?.click();
  };
  return [node("strong", "", "Changed files"), bar(filter, action("Open file", () =>
    (list.querySelector(".active") ?? list.firstElementChild)?.click())), list];
}

function chatSidebar(data) {
  const conversation = data?.history ?? [];
  const compose = state.presetDraft
    ? Object.assign(node("textarea", "pr-review-draft-input"), {ariaLabel:"Ask a question or request a change", value:state.message ?? ""})
    : input("Ask about the code", state.message ?? "");
  compose.placeholder = "Ask about the code…";
  compose.oninput = () => { state.message = compose.value; };
  compose.onkeydown = event => {
    if (event.key === "Enter" && (!state.presetDraft || event.metaKey)) sendMessage();
  };
  const submit = primary("Send", sendMessage);
  const stop = action("Stop", stopOperation);
  submit.disabled = longOperation === "ask";
  stop.disabled = longOperation !== "ask";
  return [
    bar(code("Review chat · Codex ACP"), grow(), action("Copy chat", () => operate(
      {op:"copy", text:conversation.map(message => (message.role === "user" ? "You" : "Agent") + "\n" + message.text).join("\n\n")},
      null, {quiet:true}))),
    node("div", "chat-reference", label(state.presetDraft ? "PR review preset · settings checked when sending" : "Model / effort · checked when sending"),
      code(`${state.board.pr ? "PR #" + state.board.pr : state.board.branch} · ${state.board.path}`)),
    node("div", "live-chat-history", conversation.map(message =>
      node("article", message.role === "user" ? "message author" : "message",
        node("strong", "accent", message.role === "user" ? "You" : "Agent"), markdownBlocks(message)))),
    barWithClass("composer", compose, submit, stop)
  ];
}

function threadsSidebar(data) {
  const refresh = action("Refresh", () => {
    state.panels.delete("Conversations");
    loadSidebar();
  });
  if (!state.board.pr) return body("Open a pull request to view conversations.");
  const filter = checked("Show hidden", !!state.showHidden, value => { state.showHidden = value; render(); });
  const threads = (data?.threads ?? []).filter(thread => state.showHidden || !thread.hidden);
  return [node("strong", "", "Review conversations"), bar(node("label", "", filter, "Show hidden"), refresh),
    threads.length ? threads.map(thread => node("section", "message",
      node("strong", "", thread.title), thread.comments.map(comment =>
        node("div", "discussion-comment", node("strong", "accent", comment.author?.login ?? ""), body(comment.body ?? comment.text ?? ""))),
      action(thread.hidden ? "Show thread" : "Hide thread", () => operate(
        {op:"hide-thread", id:thread.id, hide:!thread.hidden},
        () => state.panels.delete("Conversations")).then(loadSidebar)))) : body("No conversations.")];
}

function notesSidebar(data) {
  if (!state.board.pr) return body("Open a pull request to take review notes.");
  if (!data) return body("Loading notes…");
  const draft = state.noteDraft ??= {text:data.text ?? "", spans:data.spans ?? []};
  const field = Object.assign(node("textarea", "notes"), {ariaLabel: "Review notes", value: draft.text});
  const preview = node("div", "note-preview-host");
  const updatePreview = () => preview.replaceChildren(draft.spans.length ? notePreview(draft.text, draft.spans) : "");
  updatePreview();
  field.oninput = () => {
    draft.spans = rebaseNoteSpans(draft.spans, draft.text, field.value);
    draft.text = field.value;
    updatePreview();
  };
  const format = (title, kind) => action(title, () => {
    const start = Array.from(field.value.slice(0, field.selectionStart)).length;
    const end = Array.from(field.value.slice(0, field.selectionEnd)).length;
    if (start === end) return;
    const exact = draft.spans.findIndex(([tag, from, to]) => tag === kind && from === start && to === end);
    if (exact < 0) draft.spans.push([kind, start, end]);
    else draft.spans.splice(exact, 1);
    updatePreview();
    field.focus();
  });
  const save = primary("Save note", () => operate(
    {op:"save-note", version:data.version, text:draft.text, spans:draft.spans},
    result => state.panels.set("Notes", {...draft, version:result.version})));
  return [node("strong", "", "Review notes"),
    bar(format("Bold", "bold"), format("Italic", "italic"), format("Underline", "underline"), save), field, preview];
}

async function sendMessage() {
  const question = state.message?.trim();
  if (!question || longOperation) return;
  const wholePr = state.presetDraft === true;
  const selected = document.getSelection();
  const from = selected?.anchorNode?.parentElement?.closest(".code-line");
  const to = selected?.focusNode?.parentElement?.closest(".code-line");
  if (!wholePr && from && to && from.dataset.path !== to.dataset.path) {
    state.notice = "Select code from one file to ask about it.";
    render();
    return;
  }
  const selection = !wholePr && from && to ? selected.toString() : "";
  const history = state.panels.get("Chat")?.history ?? [];
  longOperation = "ask";
  state.message = "";
  state.presetDraft = false;
  const pending = [...history, {role:"user", text:question}];
  state.panels.set("Chat", {history:pending});
  render();
  await operate({op:"ask", question, review_preset:wholePr, selection, selection_file:wholePr ? undefined : from?.dataset.path}, result => {
    state.panels.set("Chat", {history: [...pending, {role:"assistant", text:result.answer, blocks:result.blocks}]});
    draft = result.diff ? result : null;
  });
  longOperation = null;
  render();
  if (draft) showDraft();
}
function showDraft() {
  const lines = draft.diff.split("\n").map(line => {
    const header = /^(---|\+\+\+)/.test(line);
    return node("pre", header ? "" : line.startsWith("+") ? "inserted" : line.startsWith("-") ? "deleted" : "", line);
  });
  const modal = dialog("Review proposed edit", node("section", "", body(draft.target), node("div", "fixture-edit-diff draft", lines)),
    action("Keep reviewing", closeDialog), primary("Push edit", async () => {
      closeDialog();
      await operate({op:"push"}, reply => {
        if (reply?.commit) {
          draft = null;
          state.revisionNotice = reply.commit + ":" + state.board.base_oid;
        }
      });
    }));
  modal.classList.add("fixture-edit");
}
