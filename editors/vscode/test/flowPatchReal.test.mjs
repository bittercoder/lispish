// The patch planner against the SVG that the vendored Mermaid really draws (test/fixtures, made by scripts/render-fixtures.mjs).
import assert from "node:assert/strict";
import { test } from "node:test";
import * as patch from "../media/flow-patch.js";
import { loadFixture, loadFixtures, parseSvg } from "./svgDom.mjs";

const node = (state, o = {}) => ({ kind: "map", op: "map", state, workers: [1, 2], in: 1, out: 1, dropped: 0, errors: 0, lastError: null, rate: { in: 0, out: 0 }, ...o });
const edge = (from, to, depth, cap, o = {}) => ({ from, to, port: null, depth, cap, pendingPuts: 0, pendingTakes: 0, closed: false, in: 0, ...o });
const state = (nodes, edges) => ({ status: "running", final: false, nodes, edges, diagnosis: null });
const drawn = (name) => {
  const f = loadFixture(name);
  const svg = parseSvg(f.svg);
  return { f, svg, graph: { mermaid: f.mermaid, mermaidIds: f.mermaidIds }, parts: patch.findParts(svg, f) };
};
const byData = (svg, cls, id) => svg.querySelectorAll("[data-id]").find((e) => e.getAttribute("data-id") === id && (e.getAttribute("class") ?? "").split(/\s+/).includes(cls));

test("the fixtures are of the Mermaid that the site vendors", () => {
  for (const f of loadFixtures()) assert.equal(f.mermaidVersion, "13.0.0", f.name);
});

test("every node of the graph that is drawn as a node is found by its data-id", () => {
  for (const f of loadFixtures()) {
    const { parts } = drawn(f.name);
    const clusters = new Set(parseSvg(f.svg).querySelectorAll("[data-id]").filter((e) => /\bcluster\b/.test(e.getAttribute("class"))).map((e) => e.getAttribute("data-id")));
    const wanted = Object.values(f.mermaidIds).filter((m) => !clusters.has(m));
    assert.deepEqual([...parts.nodes.keys()].sort(), wanted.sort(), f.name);
  }
});

test("edges are found by the ids Mermaid gives them, with their labels where they have one", () => {
  const { parts } = drawn("triage");
  assert.deepEqual([...parts.edges.keys()], ["L_n_tickets_n_route_0", "L_n_route_n_enrich_0", "L_n_route_n_all_0", "L_n_enrich_n_all_0", "L_n_all_n_store_0", "L_n_route_n_drop_spam_0"]);
  for (const e of parts.edges.values()) assert.equal(e.line.tagName, "path"), assert.ok(!/marker/.test(e.line.getAttribute("class") ?? ""));
  assert.match(parts.edges.get("L_n_route_n_all_0").label.textContent, /urgent; 0\/64/);
});

test("a state recolours the nodes (Mermaid bakes the classDef colours in) and marks the edges", () => {
  const { svg, parts, graph } = drawn("triage");
  const p = patch.createPatcher(parts, graph);
  p.apply(state(
    { tickets: node("running"), route: node("blocked-on-put"), enrich: node("failed", { errors: 2, lastError: { message: "boom" } }), all: node("idle"), store: node("done"), "drop-spam": node("idle") },
    [edge("tickets", "route", 1, 64), edge("route", "enrich", 60, 64, { port: "normal" }), edge("route", "all", 0, 64, { port: "urgent" }), edge("enrich", "all", 10, 10), edge("all", "store", 0, 64), edge("route", "drop-spam", 0, 64, { port: "spam" })]
  ));
  const routeG = byData(svg, "node", "n_route");
  assert.match(routeG.getAttribute("class"), /^node default blocked\b/);
  assert.match(routeG.children.find((c) => c.tagName !== "text").getAttribute("style"), /fill:#ffe9b3/);
  assert.match(byData(svg, "node", "n_enrich").getAttribute("class"), /\blf-failing\b/);
  assert.equal(parts.edges.get("L_n_enrich_n_all_0").line.getAttribute("class"), "lf-sat-full");
  assert.equal(parts.edges.get("L_n_route_n_enrich_0").line.getAttribute("class"), "lf-sat-high");
  assert.equal(parts.edges.get("L_n_tickets_n_route_0").label.textContent, "1/64");
  assert.equal(parts.edges.get("L_n_route_n_enrich_0").label.textContent, "normal; 60/64", "the port stays in the label");
  assert.equal(parts.edges.get("L_n_enrich_n_all_0").label.textContent, "slide 10; 10/10", "so does the buffer's overflow");
});

test("edges between the same nodes are told apart by the index Mermaid puts in their ids", () => {
  const g = { mermaid: "flowchart LR\n  n_a -->|x| n_b\n  n_a -->|y| n_b\n  n_b --> n_a", mermaidIds: { a: "n_a", b: "n_b" } };
  const edges = [edge("b", "a", 0, 1), edge("a", "b", 0, 1, { port: "y" }), edge("a", "b", 0, 1, { port: "x" })];
  assert.deepEqual(patch.edgeDataIds(g, edges), ["L_n_b_n_a_0", "L_n_a_n_b_0", "L_n_a_n_b_1"]);
});

test("an edge that has no label in the drawing is given one", () => {
  const { svg, parts, graph } = drawn("twin-static");
  const p = patch.createPatcher(parts, graph);
  p.apply(state({ a: node("running"), b: node("running"), c: node("running"), d: node("idle") }, [edge("a", "b", 3, 16), edge("b", "c", 0, 3), edge("c", "d", 0, 16)]));
  const group = byData(svg, "edge", "L_n_a_n_b_0");
  assert.equal(group.children.find((c) => c.tagName === "text").textContent, "3/16");
  assert.equal(byData(svg, "edgeLabel", "L_n_b_n_c_0").querySelector("text").textContent, "slide 3; 0/3");
});

test("a node inside a subflow is patched like any other", () => {
  const { svg, parts, graph } = drawn("orders");
  patch.createPatcher(parts, graph).apply(state({ "enrich/lookup": node("running", { workers: [2, 8] }) }, []));
  const g = byData(svg, "node", "n_enrich__lookup");
  assert.match(g.getAttribute("class"), /\brunning\b/);
  assert.equal(g.children.find((c) => /lf-badge/.test(c.getAttribute("class") ?? "")).textContent, "2/8");
});

test("a click on a drawn node gives the node id by the data-id of the element", () => {
  const { graph } = drawn("orders");
  assert.equal(patch.nodeIdOfElement(graph, "n_enrich__lookup"), "enrich/lookup");
  assert.equal(patch.nodeIdOfElement(graph, "zz"), null);
});

test("a drawing in which nothing is found says so, so that the panel can show a table instead", () => {
  const { graph } = drawn("triage");
  const empty = patch.findParts(parseSvg("<svg></svg>"), graph);
  assert.equal(patch.isBlind(empty, graph), true);
  assert.equal(patch.isBlind(drawn("triage").parts, graph), false);
});
