// Draws each fixture flow with the vendored Mermaid in a headless browser, patches a live state onto the drawing with the
// panel's own modules and checks what the page then shows: classes, colours and label texts. Skips (exit 0) when there
// is no browser or no playwright-core; see scripts/browser.mjs. Run with: npm run test:panel-dom
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { openBrowser } from "./browser.mjs";

const opened = await openBrowser();
if (opened.why) {
  console.log(`panel-dom: skipped, ${opened.why}`);
  process.exit(0);
}
const fixtures = fs.readdirSync(path.join(import.meta.dirname, "..", "test", "fixtures")).filter((f) => f.endsWith(".json")).map((f) => JSON.parse(fs.readFileSync(path.join(import.meta.dirname, "..", "test", "fixtures", f), "utf8")));
let failed = 0;
for (const fixture of fixtures) {
  try {
    const result = await opened.page.evaluate(async ({ mermaid, mermaidIds }) => {
      const patch = await import("/flow-patch.js");
      await window.__render(mermaid, "light");
      const svg = document.querySelector("#diagram svg");
      const graph = { mermaid, mermaidIds };
      const parts = patch.findParts(svg, graph);
      const ids = Object.keys(mermaidIds).filter((id) => parts.nodes.has(mermaidIds[id]));
      const lines = patch.edgeLines(mermaid);
      const back = Object.fromEntries(Object.entries(mermaidIds).map(([k, v]) => [v, k]));
      const edges = lines.map((l) => ({ from: back[l.from], to: back[l.to], port: null, depth: 7, cap: 8, in: 1 }));
      const nodes = Object.fromEntries(ids.map((id, i) => [id, { kind: "map", state: i % 2 ? "failed" : "running", workers: [1, 2], in: 1, out: 1, errors: 0, rate: {} }]));
      const patcher = patch.createPatcher(parts, graph);
      patcher.apply({ nodes: Object.fromEntries(Object.entries(nodes).map(([k, n]) => [k, { ...n, state: "done" }])), edges });
      const writes = patcher.apply({ nodes, edges }); // colours are written again when the state changes
      const fill = (id) => getComputedStyle(parts.nodes.get(mermaidIds[id]).querySelector("rect, polygon, circle, path")).fill;
      return {
        blind: patch.isBlind(parts, graph), writes, found: parts.nodes.size, ids,
        fills: ids.map((id) => [id, fill(id)]),
        labels: [...svg.querySelectorAll(".edgeLabel text, .lf-edge-label")].map((t) => t.textContent),
        satClasses: [...svg.querySelectorAll(".edge > path:not(.marker)")].map((p) => p.getAttribute("class")),
        edgeCount: lines.length,
      };
    }, fixture);
    assert.equal(result.blind, false, "the panel finds no nodes in the drawing");
    assert.ok(result.found > 0 && result.writes > 0);
    assert.equal(result.satClasses.length, result.edgeCount, "an edge line for each edge of the text");
    assert.ok(result.satClasses.every((c) => /lf-sat-high/.test(c)), `edge classes ${result.satClasses}`);
    assert.equal(result.labels.length, result.edgeCount, "a label for each edge");
    assert.ok(result.labels.every((t) => /7\/8$/.test(t)), `labels ${result.labels}`);
    const colour = (i) => result.fills[i][1];
    assert.equal(colour(0), "rgb(207, 232, 255)", "a running node takes the running colour");
    if (result.fills.length > 1) assert.equal(colour(1), "rgb(255, 201, 201)", "a failed node takes the failed colour");
    console.log(`panel-dom: ${fixture.name} ok (${result.found} nodes, ${result.edgeCount} edges, ${result.writes} writes)`);
  } catch (error) {
    failed++;
    console.error(`panel-dom: ${fixture.name} FAILED: ${error.message}`);
  }
}
await opened.close();
process.exit(failed ? 1 : 0);
