function chooseSource(choice) {
  Object.assign(state, {mode: choice.number ? "pr" : "branch",
    value: String(choice.number ?? choice.branch), base: choice.base ?? state.base});
  return openReview();
}

function bindSourceFinder(target, suggestions) {
  let index = 0;
  let choices = [];
  function highlight() {
    Array.from(suggestions.children).forEach((option, at) => {
      option.setAttribute("aria-selected", String(at === index));
      if (at === index) {
        target.setAttribute("aria-activedescendant", option.id);
        option.scrollIntoView({block:"nearest"});
      }
    });
  }
  function hide() {
    clearTimeout(sourceTimer);
    sourceGeneration++;
    suggestions.hidden = true;
    target.setAttribute("aria-expanded", "false");
    target.removeAttribute("aria-activedescendant");
  }
  function choose(choice) {
    hide();
    chooseSource(choice);
  }
  target.oninput = () => {
    state.value = target.value;
    hide();
    const query = target.value.trim();
    if (query) sourceTimer = setTimeout(async () => {
      const generation = sourceGeneration;
      const number = /^#?\d+$/.test(query);
      const results = await Promise.allSettled([
        request({op:"pr-options", query}),
        number ? null : request({op:"branch-options", query})
      ]);
      if (generation !== sourceGeneration || !target.isConnected) return;
      const [prs, branches] = results.map(result => result.status === "fulfilled" ? result.value : null);
      choices = [
        ...(prs?.options ?? []).slice(0, 5).map(pr => ({number:pr.number, title:`#${pr.number}  ${pr.title}`})),
        ...(branches?.options ?? []).slice(0, 5).map(branch => ({branch, base:branches.base, title:"Branch  " + branch}))
      ];
      if (!choices.length) {
        const status = root.querySelector(".revision");
        if (status) status.textContent = prs || branches ? "No matching pull requests or branches." : "Could not load suggestions.";
        return;
      }
      suggestions.replaceChildren(...choices.map((choice, at) => {
        const option = action(choice.title, () => choose(choice));
        option.id = "review-source-option-" + at;
        option.setAttribute("role", "option");
        option.tabIndex = -1;
        option.onpointerdown = event => event.preventDefault();
        return option;
      }));
      index = 0;
      suggestions.hidden = false;
      target.setAttribute("aria-expanded", "true");
      highlight();
    }, 350);
  };
  target.onblur = hide;
  target.onkeydown = event => {
    if (event.key === "Escape") hide();
    else if (event.key === "Enter") {
      event.preventDefault();
      if (!suggestions.hidden && choices[index]) choose(choices[index]);
      else {
        const query = target.value.trim();
        if (/^#?\d+$/.test(query)) choose({number:Number(query.replace("#",""))});
        else if (query.includes("/")) choose({branch:query});
        else browsePullRequests(query);
      }
    } else if (!suggestions.hidden && ["ArrowUp", "ArrowDown"].includes(event.key)) {
      event.preventDefault();
      index = Math.max(0, Math.min(choices.length - 1, index + (event.key === "ArrowDown" ? 1 : -1)));
      highlight();
    }
  };
}

function browsePullRequests(term) {
  const query = input("Find a pull request", term);
  const help = body("Enter a PR number or words from the title.");
  const results = node("select", "fixture-branch-results");
  results.size = 7;
  results.setAttribute("aria-label", "Matching pull requests");
  const open = primary("Open PR", () => {
    if (!results.value) return;
    closeDialog();
    chooseSource({number:Number(results.value)});
  });
  open.disabled = true;
  const retry = action("Retry", search);
  const modal = dialog("Find a pull request", node("div", "live-branch-picker", query, help, results),
    retry, action("Cancel", closeDialog), open);
  modal.classList.add("fixture-pr-finder");
  let generation = 0;
  let timer;
  async function search() {
    const current = ++generation;
    open.disabled = retry.disabled = true;
    help.textContent = "Looking up pull requests…";
    try {
      const data = await request({op:"pr-options", query:query.value.trim()});
      if (!modal.open || current !== generation) return;
      const options = data.options.map(pr =>
        Object.assign(node("option", "", `#${pr.number}  ${pr.title}`), {value:String(pr.number)}));
      results.replaceChildren(...options);
      results.selectedIndex = options.length ? 0 : -1;
      open.disabled = !options.length;
      help.textContent = options.length ? "Enter a PR number or words from the title." : "No matching pull requests.";
    } catch (error) {
      if (modal.open && current === generation) help.textContent = String(error.message ?? error);
    } finally {
      if (current === generation) retry.disabled = false;
    }
  }
  query.oninput = () => {
    generation++;
    open.disabled = true;
    clearTimeout(timer);
    timer = setTimeout(search, 250);
  };
  query.onkeydown = event => {
    if (event.key === "Enter" && !open.disabled) open.click();
    if (event.key === "ArrowDown" && results.options.length) {
      event.preventDefault();
      results.focus();
    }
  };
  results.ondblclick = () => open.click();
  query.focus();
  search();
}

function browseBranches() {
  const query = input("Find a branch");
  const help = body("Type part of a branch name.");
  const results = node("select", "fixture-branch-results");
  results.size = 7;
  results.setAttribute("aria-label", "Matching branches");
  const fetch = action("Fetch", () => loadBranches(true));
  const use = primary("Use branch", useBranch);
  use.disabled = true;
  const modal = dialog("Browse branches", node("div", "live-branch-picker", query, help, results),
    fetch, action("Cancel", closeDialog), use);
  branchDialog = {modal, query, help, results, fetch, use, loading:false, base:null};
  query.oninput = () => {
    clearTimeout(branchDialog.timer);
    results.replaceChildren();
    use.disabled = true;
    branchDialog.timer = setTimeout(() => loadBranches(false), 180);
  };
  query.onkeydown = event => {
    if (event.key === "ArrowDown" && results.options.length) {
      event.preventDefault();
      results.focus();
    }
    if (event.key === "Enter" && !use.disabled) useBranch();
  };
  results.ondblclick = useBranch;
  results.onkeydown = event => { if (event.key === "Enter") useBranch(); };
  query.focus();
  loadBranches(false);
}
async function loadBranches(fetch) {
  const active = branchDialog;
  if (!active || active.loading) return;
  const query = active.query.value.trim();
  active.loading = true;
  active.fetch.disabled = true;
  active.use.disabled = true;
  active.help.textContent = fetch ? "Fetching branches…" : "Looking up branches…";
  try {
    const reply = await request({op:"branch-options", query, fetch});
    if (active !== branchDialog || query !== active.query.value.trim()) return;
    active.base = reply.base;
    active.results.replaceChildren(...reply.options.map(branch => node("option", "", branch)));
    active.results.selectedIndex = reply.options.length ? 0 : -1;
    active.use.disabled = !reply.options.length;
    active.help.textContent = reply.options.length ? "Type part of a branch name." : "No matching branches.";
  } catch (error) {
    if (active === branchDialog) active.help.textContent = String(error.message ?? error);
  } finally {
    active.loading = false;
    active.fetch.disabled = false;
    if (active === branchDialog && query !== active.query.value.trim()) loadBranches(false);
  }
}
function useBranch() {
  if (!branchDialog?.results.value) return;
  Object.assign(state, {mode:"branch", value:branchDialog.results.value,
    base:state.base || branchDialog.base || "origin/main"});
  closeDialog();
  render();
  root.querySelector(".review-target")?.focus();
}
