// Regenerates test/fixtures/*.json: for each flow of scripts/flows.lsp, the Mermaid text and ids that the panel is given
// and the SVG that the vendored Mermaid really draws from it. Run it when Mermaid is updated or flows.lsp changes:
//   node editors/vscode/scripts/render-fixtures.mjs
// It needs dotnet (to print the flows), Chrome or Chromium and playwright-core (see scripts/browser.mjs).
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { pathToFileURL } from "node:url";
import { openBrowser, repoRoot } from "./browser.mjs";

/** The flows that flows.lsp printed: lines @@name TAB mermaid (a quoted string) TAB ids (a Lispish map of name to "mermaid-id"). */
export function parseFlows(output) {
  return output.split("\n").filter((l) => l.startsWith("@@")).map((line) => {
    const [head, mermaid, ids] = line.split("\t");
    const mermaidIds = {};
    for (const m of ids.matchAll(/([^\s{}]+) "([^"]*)"/g)) mermaidIds[m[1]] = m[2];
    return { name: head.slice(2), mermaid: JSON.parse(mermaid), mermaidIds };
  });
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) {
  const framework = process.env.LISPISH_FRAMEWORK ? [`-p:LispishFramework=${process.env.LISPISH_FRAMEWORK}`] : [];
  const out = execFileSync("dotnet", ["run", ...framework, "--project", path.join(repoRoot, "src/Lispish"), "--", path.join(import.meta.dirname, "flows.lsp")], { encoding: "utf8", maxBuffer: 1 << 26 });
  const opened = await openBrowser();
  if (opened.why) {
    console.error(`Cannot render: ${opened.why}`);
    process.exit(1);
  }
  const dir = path.join(import.meta.dirname, "..", "test", "fixtures");
  fs.mkdirSync(dir, { recursive: true });
  for (const flow of parseFlows(out)) {
    const svg = await opened.page.evaluate(([text, theme]) => window.__render(text, theme), [flow.mermaid, "light"]);
    const version = /data-mermaid-version="([^"]+)"/.exec(svg)?.[1] ?? null;
    fs.writeFileSync(path.join(dir, `${flow.name}.json`), JSON.stringify({ ...flow, mermaidVersion: version, svg }, null, 1) + "\n");
    console.log(`${flow.name}: ${svg.length} bytes of svg (mermaid ${version})`);
  }
  await opened.close();
}
