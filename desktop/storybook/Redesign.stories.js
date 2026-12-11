import diff from "./publish-review.fixture.json";
import * as ui from "./components.js";
import entries from "./review-inbox.fixture.json";
import "./redesign.css";

export default { title: "Code Flow/Design preview" };

function prototype(initial) {
  const root = ui.scene(document.createDocumentFragment());
  root.classList.add("cf-design");
  const shell = document.createElement("div");
  const content = document.createElement("section");
  content.className = "design-content";
  root.append(shell, content);
  const files = [];
  for (const row of diff.rows) {
    if (row.kind === "heading") files.push({path: row.text, lines: []});
    else if (row.text) files.at(-1).lines.push(row);
  }
  const descriptions = [
    ["Show the Publish button", "The review screen gives the reviewer a way to publish the draft."],
    ["Confirm publication", "The worker now reports success when publish runs."],
    ["Remove the old guide", "The previous publishing instructions are removed."],
    ["Record publication", "Documents can be marked as published and carry a publication date."],
    ["Check test coverage", "The new test names the behavior. Check for an assertion that verifies it."],
    ["Use the document model", "The model changes from legacy to document."],
    ["Trim the name", "Formatting removes whitespace at both ends of a name."],
  ];
  const approved = new Set();
  let current = 0;
  let page;
  function openFile(index) {
    current = Math.max(0, Math.min(index, files.length - 1));
    show("workspace");
  }

  function toggle() {
    if (approved.has(current)) {
      approved.delete(current);
    } else {
      approved.add(current);
      if (current < files.length - 1) current++;
    }
    openFile(current);
  }

  function routeButton(index) {
    const button = document.createElement("button");
    button.className = "route-stop";
    button.innerHTML = "<span></span><strong></strong><small></small>";
    button.querySelector("span").textContent = approved.has(index) ? "✓" : String(index + 1).padStart(2, "0");
    button.querySelector("strong").textContent = descriptions[index][0];
    button.querySelector("small").textContent = page === "overview" ? descriptions[index][1] : files[index].path.split("/").pop();
    if (page === "workspace" && index === current) button.setAttribute("aria-current","step");
    button.onclick = () => openFile(index);
    return button;
  }
  let query = "";
  let oldest = false;
  function show(next) {
    page = next;
    shell.innerHTML = '<header class="design-mast"><strong>Code Flow</strong><nav aria-label="Review navigation"></nav></header>';
    const nav = shell.querySelector("nav");
    for (const [id, label] of [["inbox","Inbox"],["overview","PR #42"],["workspace","Review by flow"]]) {
      const button = document.createElement("button");
      button.textContent = label;
      if (page === id) button.setAttribute("aria-current","page");
      button.onclick = () => show(id);
      nav.append(button);
    }
    content.replaceChildren();
    if (page === "inbox") {
      content.innerHTML = '<div class="design-page"><h1>Review inbox</h1><div class="design-filters"><input type="search" aria-label="Search pull requests" placeholder="Search title, author or branch"><select aria-label="Sort by creation date"><option>Newest first</option><option>Oldest first</option></select></div><div class="design-results"></div></div>';
      const input = content.querySelector("input");
      const sort = content.querySelector("select");
      input.value = query;
      sort.selectedIndex = oldest ? 1 : 0;
      function list() {
        const results = content.querySelector(".design-results");
        results.replaceChildren();
        const matches = entries.filter(pr => [pr.title, pr.author, pr.branch, pr.summary, pr.id].join(" ").toLowerCase().includes(query.toLowerCase()));
        const groups = Map.groupBy(oldest ? matches : matches.slice().reverse(), pr => pr.stack || pr.id);
        for (const group of groups.values()) {
          const block = document.createElement("section");
          block.className = group[0].stack ? "design-stack" : "design-single";
          if (group[0].stack) {
            const heading = document.createElement("h2");
            heading.textContent = "Stack #" + group[0].stack;
            block.append(heading);
          }
          for (const pr of group.sort((a,b) => a.position - b.position)) {
            const row = document.createElement("article");
            row.innerHTML = '<div class="design-index"></div><div><div class="design-byline"></div><h3></h3><p></p><code></code></div><div class="design-date"></div>';
            row.querySelector(".design-index").textContent = pr.position || "";
            row.querySelector(".design-byline").textContent = "@" + pr.author + "   /   #" + pr.id;
            row.querySelector("h3").textContent = pr.title;
            if (pr.id === 42) {
              const link = document.createElement("button");
              link.textContent = pr.title + " →";
              link.onclick = () => show("overview");
              row.querySelector("h3").replaceChildren(link);
            }
            row.querySelector("p").textContent = pr.summary;
            row.querySelector("code").textContent = pr.branch;
            const dates = row.querySelector(".design-date");
            for (const [label,value] of [["Created",pr.created],["Review requested",pr.requested]]) {
              if (!value) continue;
              const line = document.createElement("div");
              line.textContent = label;
              const date = document.createElement("time");
              date.textContent = value;
              line.append(date);
              dates.append(line);
            }
            block.append(row);
          }
          results.append(block);
        }
        if (!matches.length) results.textContent = "No matching pull requests.";
      }
      input.oninput = () => { query = input.value; list(); };
      sort.onchange = () => { oldest = sort.selectedIndex === 1; list(); };
      list();
    } else {
      const panel = document.createElement("div");
      panel.className = "design-page focus-" + page;
      content.append(panel);
      if (page === "overview") {
        panel.innerHTML = `
          <div class="plan-meta">@alex · PR #42 &nbsp; / &nbsp; feature/publishing → main</div>
          <h1>Confirm document publication</h1>
          <p class="plan-lead">Reviewers can publish a draft from the review screen. The document can now show when it was published.</p>
          <div class="plan-stats">7 files changed &nbsp; · &nbsp; +12 −4 &nbsp; · &nbsp; Approved</div>
          <div class="review-heading"><h2>Review path</h2><button class="go"></button></div>
          <section class="route"></section>
          <details><summary>5 other changed files</summary></details>`;
        const start = panel.querySelector(".go");
        start.textContent = approved.size ? "Resume review →" : "Review by flow →";
        start.onclick = () => openFile(current);
        files.forEach((file, i) => panel.querySelector(i < 2 ? ".route" : "details").append(routeButton(i)));
        start.focus({preventScroll:true});
      } else {
        const file = files[current];
        panel.innerHTML = `
          <div class="review-heading"><h2>Confirm document publication</h2><strong aria-live="polite"></strong></div>
          <progress max="7"></progress>
          <div class="reading">
            <section class="route"><h3>Review by flow</h3></section>
            <section class="source-step" tabindex="-1">
              <h2></h2><p></p><code></code><pre></pre>
              <footer><button class="previous">← Back</button><button class="next">Next →</button><button class="go"></button></footer>
            </section>
          </div>`;
        panel.querySelector("progress").value = approved.size;
        panel.querySelector("[aria-live]").textContent = approved.size === files.length ? "Review complete" : approved.size + " of " + files.length + " reviewed";
        const route = panel.querySelector(".route");
        files.forEach((item, index) => {
          if (index === 2) route.insertAdjacentHTML("beforeend","<h3>Other changed files</h3>");
          route.append(routeButton(index));
        });
        const source = panel.querySelector(".source-step");
        source.querySelector("h2").textContent = descriptions[current][0];
        source.querySelector("p").textContent = descriptions[current][1];
        source.querySelector("code").textContent = file.path;
        for (const line of file.lines) {
          const row = document.createElement("span");
          row.className = line.kind;
          row.textContent = (line.sign || " ") + "  " + line.text;
          source.querySelector("pre").append(row);
        }
        const previous = source.querySelector(".previous");
        const next = source.querySelector(".next");
        previous.disabled = current === 0;
        next.disabled = current === files.length - 1;
        previous.onclick = () => openFile(current - 1);
        next.onclick = () => openFile(current + 1);
        const approve = source.querySelector(".go");
        approve.textContent = approved.has(current) ? "Undo approval" : current === files.length - 1 ? "Approve" : "Approve & advance";
        approve.onclick = toggle;
        source.insertAdjacentHTML("beforeend","<small>← → Navigate &nbsp; · &nbsp; Space or V to approve or undo</small>");
        source.focus({preventScroll:true});
      }
    }
  }
  root.onkeydown = event => {
    if (page !== "workspace" || event.altKey || event.ctrlKey || event.metaKey || event.repeat) return;
    if (event.key === " " && event.target.closest("button")) return;
    if ([" ", "v", "V"].includes(event.key)) toggle();
    else if (event.key === "ArrowRight") openFile(current + 1);
    else if (event.key === "ArrowLeft") openFile(current - 1);
    else return;
    event.preventDefault();
  };
  show(initial);
  requestAnimationFrame(() => root.querySelector(".source-step, .plan-review .go")?.focus({preventScroll:true}));
  return root;
}
export const ReviewInbox = {render: () => prototype("inbox")};
export const PrOverview = {render: () => prototype("overview")};
export const FlowWorkspace = {render: () => prototype("workspace")};
