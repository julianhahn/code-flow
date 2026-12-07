const el = (tag, cls, ...children) => Object.assign(document.createElement(tag), {className: cls});
export function node(tag, cls, ...children) {
  const instance = el(tag, cls);
  instance.append(...children.flat(Infinity));
  return instance;
}
export const button = (text, kind = "") => node("button", kind, text);
export const label = text => node("small", "", text);
export const bar = (...items) => node("div", "bar", ...items);
export const grow = () => node("span", "grow");
export const heading = text => node("h1", "", text);
export const body = (...content) => node("p", "", ...content);
export const code = text => node("code", "", text);
export const input = (name, value = "") => Object.assign(node("input", "grow"), {ariaLabel: name, value});
export function picker(name, ...options) {
  return Object.assign(node("select", "", options.map(text => node("option", "", text))), {ariaLabel: name});
}

export function reviewScene(tokens, children, dark = false, tight = false) {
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

export function progress(done = 3, total = 9) {
  return node("section", "progress", node("strong", "", (total - done) + (total - done === 1 ? " box left" : " boxes left")),
    label(done + "/" + total), Object.assign(node("progress", ""), {max: total, value: done}));
}
export function fixtureDiff(rows, syntax, selected, match) {
  const syntaxByRow = new Map();
  for (const span of syntax) {
    if (!syntaxByRow.has(span[1])) syntaxByRow.set(span[1], []);
    syntaxByRow.get(span[1]).push(span);
  }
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


export function folderWorld(files, makeCard) {
  const world = node("div", "publish-world folder-world");
  const columns = new Map();
  for (const file of files) {
    if (!columns.has(file.column)) columns.set(file.column, []);
    columns.get(file.column).push(file);
  }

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
  let bottom = 0;
  for (const [column, entries] of columns) {
    place(node("strong", "folder-node", column.toUpperCase()), left, 25);
    const folders = new Map();
    let top = 74;
    let right = left;
    for (const file of entries) {
      const parts = file.path.split("/");
      let parent;
      let prefix = "";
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
      connect(parent, x, top, file.status[0]);
      place(makeCard(file), x, top);
      top += 74 + 17 * file.rows.length;
      right = Math.max(right, x + 390);
    }
    left = right + 86;
    bottom = Math.max(bottom, top);
  }
  return {world, width:left, height:bottom};
}
