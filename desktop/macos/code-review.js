function codePaneLive() {
  const board = state.board;
  const item = current();
  const step = board.steps[board.step];
  const flow = !board.evidence_focus ? board.flow_diff : null;
  const rows = flow?.rows ?? board.code_rows ?? [];
  const selected = state.match ? null : flow?.row ?? board.row;
  const diff = node("section", "diff live-diff",
    state.textView && !state.searching ? node("pre", "plain-diff", rows.map(row =>
      row.number == null ? row.text : `${row.number} ${row.sign} ${row.text}`).join("\n")) :
      fixtureDiff(rows, flow?.syntax ?? board.syntax ?? [], selected, state.match));
  diff.onclick = findDefinition;
  diff.style.setProperty("--code-size", (board.code_font_size ?? 13) + "px");
  diff.querySelectorAll(".code-line").forEach((line, index) => {
    const row = rows[index];
    if (row.number != null) {
      line.dataset.path = row.file ?? board.path;
      line.dataset.line = row.number;
      line.dataset.side = row.kind === "deleted" ? "base" : "head";
    }
  });
  const fileIndex = board.items.findIndex(candidate => candidate.kind === "file" && candidate.path === board.path);
  const viewedFile = board.items[fileIndex];
  const evidence = board.evidence_focus && board.evidence.find(file => file.index === board.selected);
  const buttonTitle = evidence ? evidence.approved ? "✓ Evidence approved" : "Approve evidence"
    : item?.kind === "box" ? item.approved ? "✓ Box approved" : "Approve box"
    : item?.approved ? "✓ File viewed" : "Mark viewed";
  return node("section", "code-pane",
    node("header", "step-header",
      bar(node("strong", "grow accent", item?.kind === "file" ? board.path.split("/").slice(0, -1).join("/") : item?.title ?? "Changed files"),
        board.steps.length ? [label(`${board.step + 1} / ${board.steps.length}`),
          action("↑", () => navigate(-1, "step")), action("↓", () => navigate(1, "step"))] : []),
      heading(step ?? (fileName(board.path) || "Select a file")),
      item?.summary ? body(item.summary) : []),
    barWithClass("diff-toolbar", Object.assign(code(board.path), {className:"grow"}),
      code(`+${flow ? board.flow_stats.additions : board.additions} / −${flow ? board.flow_stats.deletions : board.deletions}`),
      !flow && board.path ? action("Copy path", () => operate({op:"copy", text:board.path}, null, {quiet:true})) : [],
      board.editor_target ? action("Open in Zed", () => operate({op:"open-in-zed", ...board.editor_target}, null, {quiet:true})) : [],
      action("Find", openSearch), action("Code", codeOptions)),
    state.searching ? searchBar() : [], diff,
    node("footer", "bar review-footer",
      node("small", "grow", rows[selected]?.number ? `Line ${rows[selected].number} · Selected step` : ""),
      item?.kind === "box" && viewedFile
        ? action(viewedFile.approved ? "✓ File viewed" : "Mark file viewed", () => approve(viewedFile, fileIndex, true)) : [],
      item ? action(buttonTitle, approveCurrent, item.approved ? "" : "primary") : []));
}
function openSearch() {
  if (!state.board) return;
  state.searching = true;
  render();
  root.querySelector(".live-search")?.focus();
}
function searchBar() {
  const query = input("Find in changed code", state.query ?? "");
  query.classList.add("live-search");
  query.oninput = () => {
    state.query = query.value;
    clearTimeout(searchTimer);
    searchTimer = setTimeout(() => searchCode(0), 180);
  };
  query.onkeydown = event => {
    if (event.key === "Enter") {
      clearTimeout(searchTimer);
      searchCode(event.shiftKey ? -1 : 1);
    }
    if (event.key === "Escape") closeSearch();
  };
  const count = state.matches ? `${state.position} / ${state.matches}` : state.query ? "0 matches" : "";
  return barWithClass("diff-search", query, label(count),
    Object.assign(action("Previous", () => searchCode(-1)), {disabled: !state.matches}),
    Object.assign(action("Next", () => searchCode(1)), {disabled: !state.matches}), action("Close", closeSearch));
}
function closeSearch() {
  clearTimeout(searchTimer);
  Object.assign(state, {searching: false, match: null, matches: 0, query: ""});
  render();
}
async function searchCode(direction) {
  const query = state.query;
  if (!query) {
    Object.assign(state, {match: null, matches: 0});
    render();
    return;
  }
  if (pendingOperations) {
    searchTimer = setTimeout(() => searchCode(direction), 120);
    return;
  }
  await operate({op:"search", query, direction,
    visible_file:state.board.active_flow == null ? state.board.selected : undefined}, result => {
    if (query !== state.query) return;
    if (result.review) acceptBoard(result.review);
    const hit = result.hit;
    state.matches = result.total;
    state.position = result.position;
    state.match = hit && {row: hit.row, first: hit.first - result.gutter, last: hit.last - result.gutter};
    state.diffFocus = true;
  });
}

function codeOptions() {
  const size = Object.assign(input("Code font size", state.board.code_font_size), {type:"number", min:8, max:24});
  const plain = checked("Use text view", !!state.textView, () => {});
  dialog("Code options", node("div", "", node("label", "bar", "Code font size", size),
    node("label", "bar", plain, "Use text view")),
    action("Cancel", closeDialog), primary("Apply", () => {
      if (!size.checkValidity()) { size.reportValidity(); return; }
      closeDialog();
      operate({op:"code-font-size", size:Number(size.value)}, result => {
        state.board.code_font_size = result.size;
        state.textView = plain.checked;
      });
    }));
}

async function findDefinition(event) {
  if (!(event.metaKey || event.ctrlKey)) return;
  const row = event.target.closest(".code-line");
  const source = row?.querySelector(".line-source");
  if (!row?.dataset.line || row.dataset.side === "base" || !source) return;
  const caret = document.caretRangeFromPoint?.(event.clientX, event.clientY);
  if (!caret || !source.contains(caret.startContainer)) return;
  const before = document.createRange();
  before.setStart(source, 0);
  before.setEnd(caret.startContainer, caret.startOffset);
  const request = {op:"definition", path:row.dataset.path, side:row.dataset.side,
    line:Number(row.dataset.line), column:Array.from(before.toString()).length + 1};
  let match;
  await operate(request, result => { match = result; }, {quiet:true});
  if (!match) return;
  dialog(match.name, node("div", "", code(`${match.path}:${match.line}`), node("pre", "draft", match.source)),
    action("Close", closeDialog), primary("Open in Zed", () => {
      closeDialog();
      operate({op:"open-in-zed", path:match.path, line:match.line, column:match.column}, () => {
        state.notice = "Opened definition in Zed.";
      }, {quiet:true});
    }));
}
