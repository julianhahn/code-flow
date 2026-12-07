const assert = (condition, message) => { if (!condition) throw new Error(message); };
const waitFor = async (predicate, description) => {
  for (let i = 0; i < 80; i++) {
    if (predicate()) return;
    await new Promise(resolve => setTimeout(resolve, 50));
  }
  throw new Error("Timed out waiting for " + description);
};
const find = (text, scope = document) => Array.from(scope.querySelectorAll("button"))
  .find(button => button.textContent.trim() === text);
const click = (text, scope) => {
  const button = find(text, scope);
  assert(button, "Missing control: " + text);
  button.click();
};
const step = () => document.querySelector(".step-header h1")?.textContent;
function assertDialogAction(text) {
  const panel = document.querySelector("dialog");
  const button = find(text, panel);
  assert(button, "Missing dialog action: " + text);
  const bounds = panel.getBoundingClientRect();
  const control = button.getBoundingClientRect();
  assert(control.right <= bounds.right && control.bottom <= bounds.bottom,
    "The dialog clips its " + text + " control");
}
function assertToolbarFits(selector) {
  const toolbar = document.querySelector(selector);
  const bounds = toolbar.getBoundingClientRect();
  for (const element of toolbar.children) {
    const control = element.getBoundingClientRect();
    assert(control.right <= bounds.right + 1 && control.bottom <= bounds.bottom + 1,
      "The toolbar clips " + element.textContent.trim());
  }
}
const pause = async () => {
  if (recording) await new Promise(resolve => setTimeout(resolve, 1700));
};
const capture = async name => {
  if (!capturing || (wide && !["chat", "divider-4k"].includes(name))) return;
  await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
  await window.webkit.messageHandlers.review.postMessage({op:"capture-fixture", name});
};
assert(document.querySelector(".full-review"), "The desktop review layout did not render.");
if (!fixture) return true;
if (stress) {
  await waitFor(() => document.querySelectorAll(".folder-file").length === 123, "large review folder map");
  const map = document.querySelector(".publish-map");
  const world = map.querySelector(".live-world");
  const frames = [];
  let previous;
  let transform = world.style.transform;
  let updates = 0;
  const start = performance.now();
  while (performance.now() - start < 2000) {
    await new Promise(resolve => requestAnimationFrame(resolve));
    const now = performance.now();
    if (previous != null) frames.push(now - previous);
    previous = now;
    if (world.style.transform !== transform) updates++;
    transform = world.style.transform;
    map.dispatchEvent(new WheelEvent("wheel", {deltaX:3, deltaY:2, cancelable:true}));
  }
  assert(updates >= 30, "Large review pan rendered fewer than 30 updates");
  const stats = frames.sort((a,b) => a - b);
  const p95 = stats[Math.floor(stats.length * .95)];
  click("Fit", document.querySelector(".map-toolbar"));
  const file = document.querySelectorAll(".folder-file .file-title")[7];
  const selectionStart = performance.now();
  file.click();
  await waitFor(() => document.querySelector(".folder-file.selected .file-title")?.textContent === file.textContent,
    "a file selection after panning");
  const selectionMs = Math.round(performance.now() - selectionStart);
  return `123 files, ${updates} camera updates in two seconds, p95 frame interval ${p95.toFixed(1)} ms, file selection ${selectionMs} ms`;
}
await waitFor(() => step() === "Open the publishing controls.", "fixture flow");
assert(document.querySelectorAll(".map .card").length === 2, "Expected two flow cards");
assert(document.querySelectorAll(".diff .file-heading").length === 7, "Expected the combined flow diff");
await capture("review");
const divider = document.querySelector(".review-divider");
const mapPane = document.querySelector(".map");
const originalWidth = mapPane.getBoundingClientRect().width;
const moveDivider = async fraction => {
  const panel = divider.parentElement.getBoundingClientRect();
  const origin = divider.getBoundingClientRect().left;
  const travel = panel.width * fraction - mapPane.clientWidth;
  divider.dispatchEvent(new PointerEvent("pointerdown", {button:0, clientX:origin}));
  const samples = recording ? 18 : 1;
  for (let frame = 1; frame <= samples; frame++) {
    divider.dispatchEvent(new PointerEvent("pointermove", {clientX:origin + travel * frame / samples}));
    if (recording) await new Promise(resolve => requestAnimationFrame(resolve));
  }
  divider.dispatchEvent(new PointerEvent("pointerup"));
};
await moveDivider(.36);
assert(mapPane.getBoundingClientRect().width < originalWidth - 20, "Divider did not move left");
await capture("divider");
await pause();
await moveDivider(.60);
assert(mapPane.getBoundingClientRect().width > originalWidth + 20, "Divider did not move right");
await capture("divider-right");
await pause();
divider.dispatchEvent(new KeyboardEvent("keydown", {key:"Home"}));

if (capturing) {
  document.querySelector('[aria-label="Toggle review sidebar"]').click();
  await waitFor(() => document.querySelector(".sidebar .chat-table"), "aligned chat fixture");
  await capture("chat");
  if (wide) {
    const splitter = document.querySelector(".review-divider");
    const panel = splitter.parentElement;
    const origin = splitter.getBoundingClientRect().left;
    splitter.dispatchEvent(new PointerEvent("pointerdown", {button:0, clientX:origin}));
    splitter.dispatchEvent(new PointerEvent("pointermove", {
      clientX:origin + panel.clientWidth * .465 - panel.querySelector(".map").clientWidth
    }));
    splitter.dispatchEvent(new PointerEvent("pointerup"));
    await capture("divider-4k");
    splitter.dispatchEvent(new KeyboardEvent("keydown", {key:"Home"}));
  }
  document.querySelector('[aria-label="Light mode"]').click();
  await waitFor(() => document.querySelector(".scene.dark"), "dark chat fixture");
  await capture("dark");
  document.querySelector('[aria-label="Light mode"]').click();
  await waitFor(() => document.querySelector(".scene:not(.dark)"), "light chat fixture");
  document.querySelector('[aria-label="Toggle review sidebar"]').click();
  click("Back to folders");
  await waitFor(() => document.querySelectorAll(".folder-file").length === 7, "aligned folder fixture");
  await capture("folders");
  click("Hide specs");
  await waitFor(() => document.querySelectorAll(".folder-file").length === 6, "aligned spec filter");
  click("Find", document.querySelector(".diff-toolbar"));
  const field = document.querySelector('[aria-label="Find in changed code"]');
  field.value = "published";
  field.dispatchEvent(new Event("input", {bubbles:true}));
  await waitFor(() => document.querySelector(".diff-match"), "aligned search fixture");
  field.blur();
  await capture("search");
  click("Close", document.querySelector(".diff-search"));
  click("Show specs");
  await waitFor(() => document.querySelectorAll(".folder-file").length === 7, "clear fixture filter");
  click("Back to flow");
  await waitFor(() => step() === "Open the publishing controls.", "restore fixture flow");
}
await pause();
const map = document.querySelector(".publish-map");
const world = map.querySelector(".live-world");
const beforePan = world.style.transform;
for (let frame = 0; frame < 16; frame++) {
  map.dispatchEvent(new WheelEvent("wheel", {deltaX:-6, deltaY:-3, cancelable:true}));
  if (recording) await new Promise(resolve => requestAnimationFrame(resolve));
}
await waitFor(() => world.style.transform !== beforePan, "map pan");
click("Fit", document.querySelector(".map-toolbar"));
const beforeZoom = world.style.transform;
for (let frame = 0; frame < 12; frame++) {
  const rect = map.getBoundingClientRect();
  map.dispatchEvent(new WheelEvent("wheel", {ctrlKey:true, deltaY:-3, cancelable:true,
    clientX:rect.left + rect.width * .3, clientY:rect.top + rect.height * .25}));
  if (recording) await new Promise(resolve => requestAnimationFrame(resolve));
}
assert(world.style.transform !== beforeZoom, "Map did not zoom");
const card = document.querySelector(".map .card");
card.dispatchEvent(new MouseEvent("dblclick", {bubbles:true}));
const pane = map.getBoundingClientRect();
const centered = card.getBoundingClientRect();
assert(Math.abs(centered.left + centered.width / 2 - (pane.left + pane.width / 2)) < 3,
  "Double-click did not center the card");
await pause();
document.querySelector('[aria-label="Light mode"]').click();
await waitFor(() => document.querySelector(".scene.dark"), "dark appearance");
await pause();
document.querySelector('[aria-label="Light mode"]').click();
await waitFor(() => document.querySelector(".scene:not(.dark)"), "light appearance");

click("Show the publish button.", document.querySelector(".map"));
await waitFor(() => step() === "Show the publish button.", "second step");
assert(document.querySelector(".diff .focused .line-source")?.textContent.includes("Publish"), "The diff did not follow the step");
await pause();
document.body.dispatchEvent(new KeyboardEvent("keydown", {key:"ArrowRight", bubbles:true}));
await waitFor(() => step() === "Mark the document as published.", "keyboard next box");
await pause();
click("Approve box");
await waitFor(() => document.querySelector(".progress small")?.textContent === "2/2", "persisted approval");
await pause();
const firstEvidence = document.querySelector('[aria-label="Select evidence for README.md"]');
const thirdEvidence = document.querySelector('[aria-label="Select evidence for libs/dbtypes/src/document.ts"]');
firstEvidence.click();
document.querySelector('[aria-label="' + thirdEvidence.getAttribute("aria-label") + '"]').dispatchEvent(
  new MouseEvent("click", {bubbles:true, shiftKey:true}));
await waitFor(() => find("Approve selected (3)"), "shift-selected evidence");
await capture("evidence");
await pause();
click("Approve selected (3)");
await waitFor(() => document.querySelector('[aria-label="Approve README.md"]')?.checked, "batch approval persisted");

document.querySelector('[aria-label="Toggle review sidebar"]').click();
await waitFor(() => document.querySelector(".sidebar .chat-table"), "rich chat history");
assert(document.querySelector(".code-pane").clientWidth > document.querySelector(".sidebar").clientWidth,
  "The sidebar leaves too little room for the diff");
await pause();
click("Files", document.querySelector(".tabs"));
await waitFor(() => document.querySelector('.sidebar [aria-label="apps/docs-frontend/src/Review.tsx"]'), "changed files");
await pause();
document.querySelector('[aria-label="Toggle review sidebar"]').click();
if (document.querySelector(".sidebar")) document.querySelector('[aria-label="Toggle review sidebar"]').click();
click("Back to folders");
await waitFor(() => document.querySelectorAll(".folder-file").length === 7, "folder diff map");
await pause();
click("Hide specs");
await waitFor(() => document.querySelectorAll(".folder-file").length === 6, "spec filter");
await pause();
click("Find", document.querySelector(".diff-toolbar"));
const search = document.querySelector('[aria-label="Find in changed code"]');
search.value = "published";
search.dispatchEvent(new Event("input", {bubbles: true}));
await waitFor(() => document.querySelector(".diff-match"), "a highlighted code search result");
await pause();
const source = document.querySelector('[aria-label="Find a review"]');
source.focus();
source.value = "FEAT PUB";
source.dispatchEvent(new Event("input", {bubbles:true}));
await waitFor(() => document.querySelector('[role="option"]')?.textContent.includes("origin/feature/publishing"),
  "shared fuzzy branch suggestion");
await capture("source-branches");
await pause();
source.dispatchEvent(new KeyboardEvent("keydown", {key:"Escape", bubbles:true}));
assert(source.getAttribute("aria-expanded") === "false", "Escape did not dismiss source suggestions");
source.value = "document publishing";
source.dispatchEvent(new Event("input", {bubbles:true}));
await waitFor(() => document.querySelector('[role="option"]')?.textContent.includes("#42"), "PR title suggestion");
await capture("source-prs");
await pause();
source.dispatchEvent(new KeyboardEvent("keydown", {key:"Enter", bubbles:true}));
await waitFor(() => document.querySelector(".pr-overview-card h1")?.textContent === "Review document publishing",
  "pull request overview");
await capture("overview");
await pause();
click("Review with agent");
await waitFor(() => document.querySelector(".pr-review-draft-input")?.value.includes("Review PR #42"), "editable PR review draft");
assert(document.querySelector(".map .card"), "The review draft should retain the flow map");
assert(!document.querySelector(".live-search"), "Code search leaked from the previous review");
assert(!document.querySelector(".sidebar .message.author"), "Opening the draft sent a chat message");
await capture("pr-review-draft");
await pause();
const draftField = document.querySelector(".pr-review-draft-input");
draftField.value = "What changed in this PR?";
draftField.dispatchEvent(new Event("input", {bubbles:true}));
click("Send", document.querySelector(".sidebar"));
await waitFor(() => document.querySelector(".live-chat-history")?.textContent.includes("This PR adds document publishing."),
  "offline review response");
await pause();
click("Files", document.querySelector(".tabs"));
document.querySelector('[aria-label="pkgs/docs-worker/src/publish.ts"]').click();
await waitFor(() => step() === "publish.ts", "file for the proposed edit");
click("Chat", document.querySelector(".tabs"));
const edit = document.querySelector('[aria-label="Ask about the code"]');
edit.value = "Please add a publication message to this file.";
edit.dispatchEvent(new Event("input", {bubbles:true}));
click("Send", document.querySelector(".sidebar"));
await waitFor(() => document.querySelector("dialog .inserted")?.textContent.includes("publicationMessage"),
  "proposed edit preview");
assertDialogAction("Push edit");
await capture("edit");
await pause();
click("Keep reviewing", document.querySelector("dialog"));
await waitFor(() => !document.querySelector("dialog[open]"), "dismiss proposed edit");
click("Notes", document.querySelector(".tabs"));
await waitFor(() => document.querySelector('[aria-label="Review notes"]'), "review notes");
const field = document.querySelector('[aria-label="Review notes"]');
field.value = "Confirm publish state ✓";
field.dispatchEvent(new Event("input", {bubbles:true}));
field.setSelectionRange(8,15);
click("Bold", document.querySelector(".sidebar"));
assert(document.querySelector(".note-preview strong")?.textContent === "publish", "Note formatting was not applied");
await capture("notes");
click("Save note", document.querySelector(".sidebar"));
await pause();
click("Conversations", document.querySelector(".tabs"));
await waitFor(() => document.querySelector(".discussion-comment")?.textContent.includes("published state"), "fixture conversation");
await pause();
click("Hide thread", document.querySelector(".sidebar"));
await waitFor(() => !document.querySelector(".discussion-comment"), "hidden conversation");
document.querySelector('[aria-label="Show hidden"]').click();
await waitFor(() => document.querySelector(".discussion-comment"), "visible hidden conversation");
click("Show thread", document.querySelector(".sidebar"));
click("Home");
await waitFor(() => document.querySelector('[aria-label^="Resume PR #42"]'), "cached pull request history");
await capture("pr-history");
document.querySelector('[aria-label^="Resume PR #42"]').click();
await waitFor(() => document.querySelector(".map .card"), "resumed pull request");
click("Back to folders");
await waitFor(() => document.querySelector(".folder-file"), "resumed pull request files");
const worker = Array.from(document.querySelectorAll(".folder-file .file-title")).find(title => title.textContent.includes("publish.ts"));
worker.click();
await waitFor(() => step() === "publish.ts", "file to restore after refresh");
const initialRevision = document.querySelector(".revision").textContent;
await window.webkit.messageHandlers.review.postMessage({op:"advance-fixture"});
click("Refresh");
await waitFor(() => find("Refresh now"), "revision notice");
await capture("refresh");
await pause();
click("Later");
assert(!find("Refresh now"), "Later did not dismiss the revision notice");
assert(document.querySelector(".revision").textContent === initialRevision, "Later changed the open revision");
click("Refresh");
await waitFor(() => find("Refresh now"), "revision notice after explicit refresh");
click("Refresh now");
await waitFor(() => document.querySelector(".revision").textContent.includes("Diff map") &&
  document.querySelector(".revision").textContent !== initialRevision && step() === "publish.ts", "reload and restore place after a moved pull request");
await pause();
if (definition) {
  const occurrence = Array.from(document.querySelectorAll('.diff [data-line="2"] .line-source span'))
    .find(span => span.textContent === "publish");
  assert(occurrence, "The fixture call needs a syntax token");
  const rect = occurrence.getBoundingClientRect();
  occurrence.dispatchEvent(new MouseEvent("click", {
    bubbles:true, metaKey:true, clientX:rect.left + rect.width * .35, clientY:rect.top + rect.height * .5
  }));
  await waitFor(() => document.querySelector("dialog h1")?.textContent === "publish", "code definition");
  assert(document.querySelector("dialog code")?.textContent === "pkgs/docs-worker/src/publish.ts:1", "Unexpected definition");
  assertToolbarFits(".map-toolbar");
  assertToolbarFits(".diff-toolbar");
  assertDialogAction("Open in Zed");
  await capture("definition");
  await pause();
  click("Open in Zed", document.querySelector("dialog"));
  await waitFor(() => document.querySelector(".revision").textContent === "Opened definition in Zed.", "editor launch");
}
return true;
