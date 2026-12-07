function mapToolbarLive(folder) {
  const meter = action(Math.round(state.zoom * 100) + "%", () => changeCamera(1));
  meter.classList.add("zoom-value");
  return node("header", "bar map-toolbar",
    node("strong", "grow", folder ? `Folder map · ${state.board.folder_map.viewed} / ${state.board.folder_map.visible} viewed`
      : state.reference ? "Flow map · References" : "Flow map"),
    action("← Back", () => navigate(-1)), action("Next →", () => navigate(1)),
    action("−", () => changeCamera(state.zoom / 1.2)), meter, action("+", () => changeCamera(state.zoom * 1.2)),
    action("Fit", fitCamera), action(state.list ? "Map" : "List", () => { state.list = !state.list; render(); }),
    folder ? action(state.board.folder_map.hide_specs ? "Show specs" : "Hide specs",
      () => boardAction("folders", {hide_specs: !state.board.folder_map.hide_specs})) : [],
    action("Options", mapOptions));
}
const flowLayouts = new WeakMap();

function buildFlowMap() {
  const board = state.board;
  const world = node("div", "publish-world live-world");
  const lanes = new Map();
  const links = node("div", "live-connections");
  world.append(links);
  board.items.forEach((item, index) => {
    if (item.kind !== "box" || item.group !== board.active_flow) return;
    const column = item.column ?? 0;
    if (!lanes.has(column)) lanes.set(column, []);
    const selected = index === board.selected;
    const card = mapCard({...item, path:fileName(item.path), activeStep:selected ? board.step : null}, selected);
    const frame = node("div", "placed", card);
    frame.dataset.index = index;
    card.querySelector("header strong").onclick = () => select(index);
    card.ondblclick = event => {
      if (!event.target.closest("input")) focusMapCard(index);
    };
    card.querySelector("input").onchange = () => approve(item, index, true);
    card.querySelectorAll("li button").forEach((row, step) => { row.onclick = () => select(index, step); });
    lanes.get(column).push({frame, index});
    world.append(frame);
  });
  const evidence = board.evidence?.length ? evidenceCards(board.evidence, board.flow_stats?.covered) : null;
  if (evidence) world.append(evidence);
  flowLayouts.set(world, () => {
    const positions = new Map();
    const columns = Array.from(lanes.keys()).sort((a,b) => a - b);
    let right = 420;
    let bottom = 30;
    columns.forEach((key, column) => {
      const x = 5 + column * (tokens.cardWidth + 80);
      let y = 30;
      for (const {frame, index} of lanes.get(key)) {
        const height = frame.offsetHeight;
        frame.style.left = x + "px";
        frame.style.top = y + "px";
        positions.set(index, {x, y, height});
        right = Math.max(right, x + frame.offsetWidth + 15);
        bottom = Math.max(bottom, y + height);
        y += Math.max(height + 87, 216);
      }
    });
    drawRoutes(links, positions, board, right, bottom);
    if (evidence) {
      const left = Math.max(435, right + 15);
      evidence.style.left = left + "px";
      right = Math.max(right, left + evidence.offsetWidth);
      bottom = Math.max(bottom, 30 + evidence.offsetHeight);
    }
    world.style.width = right + "px";
    world.style.height = bottom + 36 + "px";
  });
  return world;
}

function drawRoutes(links, positions, board, width, height) {
  const namespace = "http://www.w3.org/2000/svg";
  const svg = document.createElementNS(namespace, "svg");
  svg.setAttribute("width", width);
  svg.setAttribute("height", height);
  for (const route of board.routes ?? []) {
    const from = positions.get(route.from);
    const to = positions.get(route.to);
    if (!from || !to) continue;
    const a = {x:from.x + tokens.cardWidth / 2, y:from.y + from.height};
    const b = {x:to.x + tokens.cardWidth / 2, y:to.y};
    const between = (a.y + b.y) / 2;
    const emphasized = route.from === board.selected || route.to === board.selected;
    const line = document.createElementNS(namespace, "path");
    line.setAttribute("d", `M ${a.x} ${a.y} V ${between} H ${b.x} V ${b.y}`);
    line.setAttribute("class", emphasized || state.connections ? "active-route" : "route");
    svg.append(line);
    if (route.label && state.connections) {
      const caption = document.createElementNS(namespace, "text");
      caption.setAttribute("x", b.x + 8);
      caption.setAttribute("y", between);
      caption.textContent = route.label;
      svg.append(caption);
    }
  }
  links.replaceChildren(svg);
}

function layOutFlowMap() {
  flowLayouts.get(root.querySelector(".live-world"))?.();
}

function toggleEvidence(files, file, event) {
  const index = files.indexOf(file);
  const pivot = state.evidencePivot;
  if (event.shiftKey && pivot != null) {
    for (const entry of files.slice(Math.min(pivot,index), Math.max(pivot,index) + 1)) {
      state.evidence.add(entry.index);
    }
  } else {
    if (state.evidence.has(file.index)) state.evidence.delete(file.index);
    else state.evidence.add(file.index);
    state.evidencePivot = index;
  }
  render();
}

function evidenceCards(files, covered) {
  const approveMarked = action(`Approve selected (${state.evidence.size})`, async () => {
    const indices = Array.from(state.evidence);
    if (!indices.length) return;
    await operate(() => ({op:"evidence-approve", ...snapshot(), indices, value:true}), board => {
      for (const index of indices) state.evidence.delete(index);
      state.evidencePivot = null;
      acceptBoard(board);
    });
  }, state.evidence.size ? "marked" : "");
  approveMarked.disabled = !state.evidence.size;
  return node("div", "publish-evidence",
    node("div", "evidence-heading", node("strong", "", "Other changes in this flow"), approveMarked,
      label(`${files.reduce((sum, file) => sum + file.changed, 0)} changed lines shown here · ${covered ?? 0} covered by flow cards`)),
    node("div", "publish-files", files.map(file => {
      const marked = state.evidence.has(file.index);
      const mark = action(marked ? "●" : "○", event => toggleEvidence(files, file, event), "round");
      mark.setAttribute("aria-label", "Select evidence for " + file.path);
      mark.setAttribute("aria-pressed", String(marked));
      const pick = event => {
        if (event.shiftKey || event.metaKey || event.ctrlKey) toggleEvidence(files, file, event);
        else select(file.index, 0, true);
      };
      return node("article", "publish-evidence-card" + (marked ? " marked" : ""),
        node("header", "", mark, Object.assign(code(file.path), {onclick:pick}),
          checked("Approve " + file.path, file.approved,
            value => boardAction("evidence-approve", {indices:[file.index], value}))),
        Object.assign(node("div", "evidence-preview", file.rows.map(previewRow)), {onclick:pick}));
    })));
}
function previewRow(row) {
  return node("pre", row.startsWith("+") ? "inserted" : /^[−-]/.test(row) ? "deleted" : "", row);
}
function buildFolderMap() {
  const board = state.board;
  const files = (board.folder_map?.files ?? []).map(file => ({...file, ...board.items[file.index]}));
  const {world, width, height} = folderWorld(files, file => {
    const card = node("article", `folder-file status-${file.status[0]}${file.index === board.selected ? " selected" : ""}`,
      bar(action(file.status + "  " + file.title, () => select(file.index), "file-title"), grow(),
        checked("Mark " + file.path + " viewed", file.approved, () => approve(file, file.index, true))),
      Object.assign(node("div", "evidence-preview", file.rows.map(previewRow)),
        {onclick: () => select(file.index)}));
    card.dataset.index = file.index;
    card.ondblclick = event => { if (!event.target.closest("input")) focusMapCard(file.index); };
    return card;
  });
  world.classList.add("live-world");
  world.style.width = width + "px";
  world.style.height = height + "px";
  return world;
}
function buildList() {
  const board = state.board;
  return node("div", "review-list", board.items.flatMap((item, index) =>
    item.kind === "box" && item.group !== board.active_flow ? [] :
      action(item.title, () => select(index), index === board.selected ? "active" : "")));
}
function mapLive() {
  const folder = state.board.active_flow == null;
  const board = node("section", "board publish-map");
  if (state.list) board.append(buildList());
  else {
    board.append(folder ? buildFolderMap() : buildFlowMap());
    bindCamera(board);
  }
  return node("section", "map", mapToolbarLive(folder), board);
}

function paintCamera() {
  const world = root?.querySelector(".live-world");
  if (!world) return;
  world.style.transform = `translate3d(${state.x}px, ${state.y}px, 0) scale(${state.zoom})`;
  root.querySelector(".zoom-value").textContent = Math.round(state.zoom * 100) + "%";
}
let nextCameraFrame;
function scheduleCamera() {
  if (nextCameraFrame != null) return;
  nextCameraFrame = requestAnimationFrame(() => {
    nextCameraFrame = null;
    paintCamera();
  });
}
function changeCamera(scale, point) {
  const board = root.querySelector(".publish-map");
  if (!board) return;
  const next = Math.min(3, Math.max(.12, scale));
  const ratio = next / state.zoom;
  const pivot = point ?? {x: board.clientWidth / 2, y: board.clientHeight / 2};
  state.x = pivot.x - (pivot.x - state.x) * ratio;
  state.y = pivot.y - (pivot.y - state.y) * ratio;
  state.zoom = next;
  paintCamera();
}
function fitCamera() {
  const world = root.querySelector(".live-world");
  if (!world) return;
  const board = world.parentElement;
  state.x = state.y = 0;
  state.zoom = Math.max(.12, Math.min(1, board.clientWidth / world.scrollWidth, board.clientHeight / world.scrollHeight));
  paintCamera();
}
function focusMapCard(index) {
  const map = root.querySelector(".publish-map");
  const card = map?.querySelector(`[data-index="${index}"]`);
  if (!card) return;
  const viewport = map.getBoundingClientRect();
  const bounds = card.getBoundingClientRect();
  const nextZoom = Math.max(.9, state.zoom);
  const ratio = nextZoom / state.zoom;
  const x = bounds.left - viewport.left - state.x + bounds.width / 2;
  const y = bounds.top - viewport.top - state.y;
  state.zoom = nextZoom;
  state.x = viewport.width / 2 - x * ratio;
  state.y = Math.max(12, (viewport.height - bounds.height * ratio) / 2) - y * ratio;
  paintCamera();
}
function keepSelectionVisible() {
  if (!state.mapFocus) return;
  state.mapFocus = false;
  const map = root.querySelector(".publish-map");
  const card = map?.querySelector(`[data-index="${state.board.selected}"]`);
  if (!card) return;
  const viewport = map.getBoundingClientRect();
  const position = card.getBoundingClientRect();
  if (position.left < viewport.left || position.left + Math.min(position.width, 48) > viewport.right) {
    state.x += viewport.left + 18 - position.left;
  }
  if (position.top < viewport.top || position.top + Math.min(position.height, 48) > viewport.bottom) {
    state.y += viewport.top + 16 - position.top;
  }
  paintCamera();
}
function bindCamera(board) {
  let drag;
  board.onpointerdown = event => {
    if (event.button !== 1) return;
    event.preventDefault();
    board.setPointerCapture(event.pointerId);
    drag = {x: event.clientX - state.x, y: event.clientY - state.y};
    board.classList.add("panning");
  };
  board.onpointermove = event => {
    if (!drag) return;
    state.x = event.clientX - drag.x;
    state.y = event.clientY - drag.y;
    scheduleCamera();
  };
  const stop = () => { drag = null; board.classList.remove("panning"); };
  board.onpointerup = stop;
  board.onlostpointercapture = stop;
  board.addEventListener("wheel", event => {
    event.preventDefault();
    if (event.ctrlKey || event.metaKey) {
      const bounds = board.getBoundingClientRect();
      changeCamera(state.zoom * Math.exp(-event.deltaY * .006), {x: event.clientX - bounds.left, y: event.clientY - bounds.top});
    } else {
      state.x -= event.deltaX;
      state.y -= event.deltaY;
      scheduleCamera();
    }
  }, {passive: false});
}
