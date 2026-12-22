import assert from "node:assert/strict";
import { test } from "node:test";
import model from "../flowModel.js";

const graph = {
  name: "triage",
  kind: "flow",
  mermaid: "flowchart LR",
  problems: [],
  nodes: [
    { id: "numbers", range: { start: { line: 1, character: 2 }, end: { line: 1, character: 30 } } },
    { id: "slow-path?", range: { start: { line: 2, character: 2 }, end: { line: 2, character: 40 } } },
  ],
  mermaidIds: { numbers: "n_numbers", "slow-path?": "n_slow_path_q" },
};

test("a click on a node finds the node of the graph by its Mermaid id and so its source range", () => {
  assert.equal(model.nodeForElement(graph, "n_slow_path_q").id, "slow-path?");
  assert.equal(model.nodeForElement(graph, "n_missing"), null);
  assert.equal(model.nodeForElement(null, "n_numbers"), null);
  assert.equal(model.nodeForElement(graph, undefined), null);
});

test("the page is locked down: a nonce, the extension's own files and no remote source", () => {
  const html = model.panelHtml({ nonce: "abc", cspSource: "vscode-resource:", viewUri: "vscode-resource:/flow-view.js" });
  const csp = /Content-Security-Policy" content="([^"]+)"/.exec(html)[1];
  assert.match(csp, /default-src 'none'/);
  assert.match(csp, /script-src 'nonce-abc' vscode-resource:/);
  assert.doesNotMatch(csp, /https?:|unsafe-eval|\*/);
  assert.match(html, /<script type="module" nonce="abc" src="vscode-resource:\/flow-view.js">/);
});

test("html in a title is escaped", () => {
  const html = model.panelHtml({ nonce: "n", cspSource: "c", viewUri: "v", title: "<b>&" });
  assert.match(html, /<title>&lt;b&gt;&amp;<\/title>/);
});

test("the graph message carries what the panel draws, and an empty one when there is no form", () => {
  assert.deepEqual(model.graphMessage(graph), { type: "graph", name: "triage", kind: "flow", mermaid: "flowchart LR", problems: [] });
  assert.equal(model.graphMessage(null).name, null);
});

test("debounce runs once after the calls stop", () => {
  const queue = [];
  const timers = { set: (f, d) => (queue.push({ f, d }), queue.length), clear: (id) => id && (queue[id - 1].f = () => {}) };
  const seen = [];
  const d = model.debounce((x) => seen.push(x), 250, timers);
  d(1);
  d(2);
  d(3);
  queue.forEach((t) => t.f());
  assert.deepEqual(seen, [3]);
  assert.equal(queue[0].d, 250);
});

test("nonces differ", () => {
  assert.notEqual(model.makeNonce(), model.makeNonce());
});

test("vendoring copies what exists in the repository and names what is missing", () => {
  const copied = [];
  const present = new Set(["/repo/src/Lispish.Site/vendor/mermaid/mermaid.min.js", "/repo/src/Lispish.Wasm/wwwroot/lispish-visuals.js", "/media/mermaid.LICENSE"]);
  const files = {
    mkdirSync() {},
    existsSync: (p) => present.has(p),
    copyFileSync: (from, to) => copied.push([from, to]),
  };
  const missing = model.vendorMedia("/repo", "/media", files);
  assert.deepEqual(missing, []);
  assert.deepEqual(copied.map(([, to]) => to), ["/media/mermaid.min.js", "/media/lispish-visuals.js"]);
  assert.deepEqual(model.vendorMedia("/nowhere", "/media-empty", { ...files, existsSync: () => false }).sort(), ["lispish-visuals.js", "mermaid.LICENSE", "mermaid.min.js"]);
});

test("the live panel's page is locked down too, and has the controls the script drives", () => {
  const html = model.liveHtml({ nonce: "N0NCE", cspSource: "vscode-resource:", viewUri: "vscode-resource:/flow-live.js", mermaidUri: "vscode-resource:/mermaid.min.js", title: "Lispish Flows" });
  assert.match(html, /default-src 'none'/);
  assert.match(html, /script-src 'nonce-N0NCE' vscode-resource:/);
  assert.doesNotMatch(html.replace(/vscode-resource:/g, ""), /https?:\/\//);
  for (const id of ["picker", "pause", "resume", "drain", "stop", "banner", "diagram", "detail", "tip", "notice"]) assert.match(html, new RegExp(`id="${id}"`));
  assert.doesNotMatch(html, /onclick=|<script>(?!<)/);
});
