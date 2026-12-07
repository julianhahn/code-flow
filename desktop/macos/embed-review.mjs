import { readFileSync, writeFileSync } from "node:fs";

const read = path => readFileSync(new URL(path, import.meta.url), "utf8");
const tokens = JSON.parse(read("../storybook/tokens.json"));
const css = read("../storybook/review.css") + "\n" + read("review.css");
const components = read("../storybook/review-ui.js").replace(/^export /gm, "");
const client = ["map.js", "code-review.js", "sidebar.js", "source-finder.js", "review.js"].map(read).join("\n");
const script = `const tokens = ${JSON.stringify(tokens)};\n${components}\n${client}`;
const page = `<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'nonce-code-flow'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
<title>Code Flow — Review</title><style>${css}</style></head>
<body><script nonce="code-flow" type="module">${script.replace(/<\/script/gi, "<\\/script")}</script></body></html>`;
const swiftString = value => `String(decoding: Data(base64Encoded: "${Buffer.from(value).toString("base64")}")!, as: UTF8.self)`;
writeFileSync(process.argv[2], `import Foundation\nlet reviewPage = ${swiftString(page)}\nlet reviewSmoke = ${swiftString(read("review-smoke.js"))}\n`);
