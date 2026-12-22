import assert from "node:assert/strict";
import { test } from "node:test";
import * as patch from "../media/flow-patch.js";

// A DOM with just what the patcher touches, counting the writes it is given.
class El {
  constructor(tag, attrs = {}) { this.tag = tag; this.attrs = { ...attrs }; this.children = []; this._text = ""; this.writes = 0; }
  getAttribute(n) { return this.attrs[n] ?? null; }
  setAttribute(n, v) { this.attrs[n] = String(v); this.writes++; }
  removeAttribute(n) { delete this.attrs[n]; this.writes++; }
  get textContent() { return this._text; }
  set textContent(v) { this._text = String(v); this.writes++; }
  append(c) { this.children.push(c); c.parent = this; }
  querySelector(sel) { return this.children.find((c) => c.tag === sel) ?? null; }
}
function fakeSvg(nodeIds, edgeCount) {
  const nodes = new Map(nodeIds.map((m) => [m, new El("g", { class: "node default", id: `flowchart-${m}-1` })]));
  const edgePaths = Array.from({ length: edgeCount }, () => new El("path", { class: "flowchart-link" }));
  const edgeLabels = Array.from({ length: edgeCount }, () => { const l = new El("g", { class: "edgeLabel" }); l.append(new El("span")); return l; });
  const doc = { createElementNS: (_, tag) => new El(tag) };
  return { nodes, edgePaths, edgeLabels, doc };
}
const graph = {
  mermaidIds: { a: "n_a", b: "n_b", c: "n_c" },
  mermaid: "flowchart LR\n  n_a[\"a\"]\n  n_b[\"b\"]\n  n_c[\"c\"]\n  n_a -->|0/0| n_b\n  n_b -->|0/0| n_c\n  classDef idle fill:#eee",
};
const node = (state, o = {}) => ({ kind: "map", op: "map", state, workers: [1, 2], in: 1, out: 1, dropped: 0, errors: 0, lastError: null, rate: { in: 0, out: 0 }, ...o });
const edge = (from, to, depth, cap, o = {}) => ({ from, to, port: null, depth, cap, pendingPuts: 0, pendingTakes: 0, closed: false, in: 0, ...o });
const state = (nodes, edges, o = {}) => ({ status: "running", final: false, nodes, edges, diagnosis: null, ...o });

test("edges are found in the diagram by their ends, in order, so that two edges of one pair are told apart", () => {
  const g = { mermaidIds: { a: "n_a", b: "n_b" }, mermaid: "flowchart LR\n  n_a -->|x| n_b\n  n_a --> n_b\n  n_b -->|\"q|r\"| n_a" };
  assert.deepEqual(patch.edgeLines(g.mermaid), [{ from: "n_a", to: "n_b" }, { from: "n_a", to: "n_b" }, { from: "n_b", to: "n_a" }]);
  const edges = [edge("b", "a", 0, 1), edge("a", "b", 0, 1, { port: "p" }), edge("a", "b", 0, 1)];
  assert.deepEqual(patch.edgeSlots(g, edges), [2, 0, 1]);
});

test("a patcher gives each node its class by state, a workers badge and a tooltip", () => {
  const svg = fakeSvg(["n_a", "n_b", "n_c"], 2);
  const p = patch.createPatcher(svg, graph);
  p.apply(state({ a: node("running"), b: node("blocked-on-put", { workers: [2, 2] }), c: node("failed", { errors: 3, lastError: { message: "boom" } }) }, [edge("a", "b", 5, 10), edge("b", "c", 10, 10)]));
  assert.match(svg.nodes.get("n_a").attrs.class, /\brunning\b/);
  assert.match(svg.nodes.get("n_b").attrs.class, /\bblocked\b/);
  assert.match(svg.nodes.get("n_c").attrs.class, /\bfailed\b/);
  assert.match(svg.nodes.get("n_c").attrs.class, /\blf-failing\b/);
  assert.match(svg.nodes.get("n_c").attrs.class, /^node default /);
  assert.equal(svg.nodes.get("n_b").querySelector("text").textContent, "2/2");
  assert.match(svg.nodes.get("n_c").querySelector("title").textContent, /errors 3: boom/);
});

test("the workers badge sits in the corner of the node, by its bounding box", () => {
  const svg = fakeSvg(["n_a"], 0);
  svg.nodes.get("n_a").getBBox = () => ({ x: -30, y: -20, width: 60, height: 40 });
  const p = patch.createPatcher(svg, graph);
  p.apply(state({ a: node("running") }, []));
  const badge = svg.nodes.get("n_a").querySelector("text");
  assert.deepEqual([badge.attrs.x, badge.attrs.y], ["28", "-8"]);
});

test("an edge shows depth/cap and a saturation class, and pulses while items pass", () => {
  const svg = fakeSvg(["n_a", "n_b", "n_c"], 2);
  const p = patch.createPatcher(svg, graph);
  const nodes = { a: node("running"), b: node("running"), c: node("idle") };
  p.apply(state(nodes, [edge("a", "b", 9, 10, { in: 5 }), edge("b", "c", 0, 10, { in: 0 })]));
  assert.equal(svg.edgeLabels[0].querySelector("span").textContent, "9/10");
  assert.match(svg.edgePaths[0].attrs.class, /lf-sat-high/);
  assert.match(svg.edgePaths[1].attrs.class, /lf-sat-empty/);
  p.apply(state(nodes, [edge("a", "b", 9, 10, { in: 9 }), edge("b", "c", 0, 10, { in: 0 })]));
  assert.match(svg.edgePaths[0].attrs.class, /lf-pulse/);
  assert.doesNotMatch(svg.edgePaths[1].attrs.class, /lf-pulse/);
  p.apply(state(nodes, [edge("a", "b", 9, 10, { in: 9 }), edge("b", "c", 0, 10, { in: 0 })]));
  assert.doesNotMatch(svg.edgePaths[0].attrs.class, /lf-pulse/);
});

test("a state that has not changed writes nothing", () => {
  const svg = fakeSvg(["n_a", "n_b", "n_c"], 2);
  const p = patch.createPatcher(svg, graph);
  const s = state({ a: node("running"), b: node("idle"), c: node("idle") }, [edge("a", "b", 1, 10), edge("b", "c", 0, 10)]);
  p.apply(s);
  const writes = () => [...svg.nodes.values(), ...svg.edgePaths, ...svg.edgeLabels.flatMap((l) => [l, l.children[0]])].reduce((n, e) => n + e.writes + e.children.reduce((m, c) => m + c.writes, 0), 0);
  const before = writes();
  assert.equal(p.apply(structuredClone(s)), 0);
  assert.equal(writes(), before);
});

test("a change of one node is a class write and a tooltip write", () => {
  const svg = fakeSvg(["n_a", "n_b", "n_c"], 2);
  const p = patch.createPatcher(svg, graph);
  const s = state({ a: node("running"), b: node("idle"), c: node("idle") }, [edge("a", "b", 1, 10), edge("b", "c", 0, 10)]);
  p.apply(s);
  s.nodes.b = node("running", { workers: [1, 2] });
  assert.equal(p.apply(s), 2);
});

test("a 200-node flow patches in time, and only the nodes that changed are written", () => {
  const ids = Array.from({ length: 200 }, (_, i) => `n${i}`);
  const svg = fakeSvg(ids.map((i) => `n_${i}`), 199);
  const g = { mermaidIds: Object.fromEntries(ids.map((i) => [i, `n_${i}`])), mermaid: "flowchart LR\n" + ids.slice(1).map((id, i) => `  n_${ids[i]} -->|0/0| n_${id}`).join("\n") };
  const p = patch.createPatcher(svg, g);
  const mk = (tick) => state(Object.fromEntries(ids.map((id, i) => [id, node(i % 10 === tick % 10 ? "running" : "idle", { in: tick })])), ids.slice(1).map((id, i) => edge(ids[i], id, 0, 10)));
  const first = p.apply(mk(0));
  assert.ok(first > 0);
  const started = performance.now();
  let writes = 0;
  for (let t = 1; t <= 40; t++) writes += p.apply(mk(t)); // ten seconds at four a second
  assert.ok(performance.now() - started < 500);
  // Each tick moves one tenth of the nodes out of running and one tenth in, plus their tooltips and the in counts.
  assert.ok(writes / 40 < 200 * 3, `writes per tick ${writes / 40}`);
});

test("a node or edge that the drawing lacks is skipped, not an error", () => {
  const svg = fakeSvg(["n_a"], 0);
  const p = patch.createPatcher(svg, graph);
  assert.doesNotThrow(() => p.apply(state({ a: node("running"), zz: node("idle") }, [edge("a", "b", 1, 1)])));
});

test("the structure of a graph is the same until its nodes or edges change", () => {
  const g1 = { mermaid: graph.mermaid, mermaidIds: graph.mermaidIds, nodes: [{ id: "a", kind: "source" }] };
  assert.equal(patch.structureKey(g1), patch.structureKey({ ...g1, nodes: [{ id: "a", kind: "source", loc: "x.lsp:3" }] }));
  assert.notEqual(patch.structureKey(g1), patch.structureKey({ ...g1, mermaid: g1.mermaid + "\n  n_c --> n_a" }));
});

test("a click on a drawn element gives the node id of the graph, however the id is spelled in the mermaid text", () => {
  const g = { mermaidIds: { "slow-path?": "n_slow_path_q", a: "n_a" } };
  assert.equal(patch.nodeIdOfElement(g, "flowchart-n_slow_path_q-12"), "slow-path?");
  assert.equal(patch.nodeIdOfElement(g, "flowchart-n_a-0"), "a");
  assert.equal(patch.nodeIdOfElement(g, "flowchart-zz-0"), null);
  assert.equal(patch.nodeIdOfElement(g, undefined), null);
});
