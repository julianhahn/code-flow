import { chromium } from "playwright";
import { createServer } from "node:http";
import { mkdir, readFile } from "node:fs/promises";
import { extname, resolve, sep } from "node:path";

const root = resolve("storybook-static");
const destination = resolve(process.argv[2] ?? "visual-output");
const mime = {".html": "text/html", ".js": "text/javascript", ".css": "text/css", ".json": "application/json"};
const server = createServer(async (req, res) => {
  const name = decodeURIComponent(new URL(req.url, "http://localhost").pathname);
  const path = resolve(root, "." + name);
  if (!path.startsWith(root + sep)) { res.writeHead(404).end(); return; }
  try {
    res.writeHead(200, {"Content-Type": mime[extname(path)] ?? "application/octet-stream"});
    res.end(await readFile(path));
  } catch { res.destroy(); }
});
await new Promise((ok, fail) => server.once("error", fail).listen(0, "127.0.0.1", ok));
let browser;
try {
  const origin = "http://127.0.0.1:" + server.address().port;
  await mkdir(destination, {recursive: true});
  const index = JSON.parse(await readFile(resolve(root, "index.json"), "utf8"));
  const fixture = JSON.parse(await readFile("publish-review.fixture.json", "utf8"));
  browser = await chromium.launch({executablePath: process.env.CODE_FLOW_CHROMIUM || undefined});
  const page = await browser.newPage({viewport: {width: 1440, height: 900}, deviceScaleFactor: 1});
  const filter = process.env.CODE_FLOW_STORY_FILTER;
  const stories = Object.values(index.entries).filter(entry =>
    entry.type === "story" && (!filter || entry.id.includes(filter)));
  if (!stories.length) throw new Error("No matching Storybook references");
  for (const story of stories) {
    const fullWindow = story.id.startsWith("code-flow-review--window-") ||
      ["code-flow-review--review", "code-flow-review--review-with-sidebar", "code-flow-review--review-dark"].includes(story.id);
    const wide = story.id.endsWith("sidebar-4-k");
    const viewport = wide ? {width: 3840, height: 2160}
      : story.id.endsWith("long-explanation-laptop") ? {width: 1280, height: 760}
      : fullWindow ? {width: 1920, height: 1009} : {width: 1440, height: 900};
    await page.setViewportSize(viewport);
    await page.goto(origin + "/iframe.html?id=" + story.id + "&viewMode=story");
    const component = page.locator("#storybook-root .scene");
    await component.waitFor();
    await page.evaluate(() => document.fonts.ready);
    if (story.id.endsWith("--window-fixture-chat-scrolled-up")) {
      const history = component.locator(".chat-history");
      await component.locator(".composer textarea").focus();
      await history.hover();
      for (const delta of [240, -240]) {
        await page.mouse.wheel(0, delta);
        await page.waitForFunction(down => {
          const pane = document.querySelector(".chat-history");
          return (down ? pane.scrollTop > 0 : pane.scrollTop === 0)
            && document.activeElement.matches(".composer textarea");
        }, delta > 0, {timeout: 2000});
      }
    }
    if (story.id.endsWith("--window-fixture-chat-long-attachment")) {
      const fits = await component.locator(".chat-history").evaluate(pane =>
        pane.scrollWidth <= pane.clientWidth && pane.scrollHeight > pane.clientHeight &&
        pane.querySelector(".author").getBoundingClientRect().right <= pane.getBoundingClientRect().right);
      if (!fits) throw new Error("Chat must scroll only vertically");
    }
    if (story.id.includes("--window-fixture-folders")) {
      const visible = await component.locator(".folder-file.selected").evaluate(card => {
        const view = card.closest(".board").getBoundingClientRect();
        const bounds = card.getBoundingClientRect();
        return bounds.left >= view.left && bounds.right <= view.right &&
          bounds.top >= view.top && bounds.bottom <= view.bottom;
      });
      if (!visible) throw new Error("Clipped folder selection in " + story.id);
    }
    if (story.id.endsWith("long-explanation-laptop") || story.id.includes("--window-fixture-long-finding")) {
      const clipped = await component.locator(".sidebar").evaluate(sidebar => {
        const input = sidebar.querySelector(".composer").getBoundingClientRect();
        const report = sidebar.querySelector(".review-findings");
        return input.bottom > window.innerHeight || report.clientHeight < 90 ||
          report.scrollWidth > report.clientWidth + 1 ||
          Array.from(report.children).some(child => child.scrollHeight > child.clientHeight + 1);
      });
      if (clipped) throw new Error(story.id + " lost Chat controls or overflows horizontally");
    }
    if (story.id === "code-flow-review--window-fixture-review") {
      const rendered = await component.locator(".line-source").allTextContents();
      const expected = fixture.rows.filter(row => row.kind !== "heading" && row.kind !== "metadata").map(row => row.text);
      if (JSON.stringify(rendered) !== JSON.stringify(expected)) throw new Error("Syntax highlighting changed the diff text");
    }
    if (story.id === "code-flow-review--window-fixture-sidebar" ||
        story.id === "code-flow-review--window-fixture-dark") {
      for (const width of [1024, 1440, viewport.width]) {
        await page.setViewportSize({width, height:viewport.height});
        const problem = await component.locator(".tabs").evaluate(tabs => {
          const bounds = tabs.getBoundingClientRect();
          const buttons = Array.from(tabs.querySelectorAll("button"));
          return buttons.length !== 4 || buttons.some(tab => {
            const rect = tab.getBoundingClientRect();
            return rect.width === 0 || rect.left < bounds.left - 1 || rect.right > bounds.right + 1 ||
              tab.scrollWidth > tab.clientWidth + 1 || tab.scrollHeight > tab.clientHeight + 1;
          });
        });
        if (problem) throw new Error(story.id + " has clipped sidebar tabs at " + width + "px");
      }
    }
    const selector = (story.id.includes("--return-lanes") || story.id.includes("--shared-calls")) ? ".lane-frame" : (story.id.includes("map-card") || story.id.endsWith("zoomed-out-map")) ? ".card-frame" : (story.id.endsWith("connected-map") || story.id.endsWith("windows-taskbar-icon")) ? ".capture-map" : (story.id.endsWith("--diff") || story.id.endsWith("--diff-selection")) ? ".capture-diff" : null;
    const target = selector ? component.locator(selector) : component;
    const name = wide ? story.id.replace(/-4-k$/, "-4k") : story.id;
    await target.screenshot({path: resolve(destination, name + ".png"), animations: "disabled"});
    if (story.id.endsWith("--window-fixture-inbox-open-actions")) {
      for (const action of ["title", "body", "keyboard"]) {
        await page.reload();
        const card = component.locator(".inbox-card");
        await component.locator(".inbox-stack header").dblclick();
        await card.locator(".inbox-meta").click();
        if (action === "title") await card.locator("h2 button").click();
        if (action === "body") await card.locator(".inbox-meta").dblclick();
        if (action === "keyboard") await card.press("Enter");
        await component.locator(".pr-eyebrow").filter({hasText: "#42"}).waitFor({timeout: 3000});
      }
    }
  }
} finally {
  await browser?.close();
  server.close();
}
