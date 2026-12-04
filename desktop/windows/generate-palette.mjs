import { readFile, writeFile } from "node:fs/promises";

const { dark, ...tokens } = JSON.parse((await readFile(new URL("../storybook/tokens.json", import.meta.url), "utf8")).replace(/^\uFEFF/, ""));
const isColor = value => typeof value === "string" && /^#[\da-f]{6}$/.test(value);
const colors = Object.entries(tokens).filter(([, value]) => isColor(value));
const header = [
  "#pragma once",
  "namespace design {",
  "struct Palette { " + colors.map(([key]) => "unsigned " + key + ";").join(" ") + " };",
  ...[["light", {}], ["dark", dark]].map(([name, overrides]) =>
    "inline constexpr Palette " + name + " { " +
    colors.map(([key, value]) => "0x" + (overrides[key] ?? value).slice(1)).join(", ") + " };"),
  ...Object.entries(tokens).filter(([, value]) => !isColor(value)).map(([key, value]) => typeof value === "number"
    ? "inline constexpr float " + key + " = " + value + ".0f;"
    : "inline constexpr wchar_t " + key + "[] = L" + JSON.stringify(value) + ";"),
  "}",
].join("\n");
await writeFile(process.argv[2], header);
