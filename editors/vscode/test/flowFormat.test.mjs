import assert from "node:assert/strict";
import { test } from "node:test";
import * as fmt from "../media/flow-format.js";

test("a state maps to one of the classes of the diagram", () => {
  assert.equal(fmt.stateClass("running"), "running");
  assert.equal(fmt.stateClass("blocked-on-put"), "blocked");
  assert.equal(fmt.stateClass("blocked-on-take"), "blocked");
  assert.equal(fmt.stateClass("failed"), "failed");
  assert.equal(fmt.stateClass("done"), "done");
  assert.equal(fmt.stateClass("idle"), "idle");
  assert.equal(fmt.stateClass("something new"), "idle");
  assert.equal(fmt.stateClass(undefined), "idle");
});

test("counts are short", () => {
  assert.equal(fmt.formatCount(0), "0");
  assert.equal(fmt.formatCount(999), "999");
  assert.equal(fmt.formatCount(12400), "12.4k");
  assert.equal(fmt.formatCount(1000), "1k");
  assert.equal(fmt.formatCount(2_500_000), "2.5M");
  assert.equal(fmt.formatCount(null), "0");
  assert.equal(fmt.formatCount(999960), "1M");
});

test("an edge is labelled with its depth over its capacity", () => {
  assert.equal(fmt.edgeLabel({ depth: 47, cap: 50 }), "47/50");
  assert.equal(fmt.edgeLabel({ depth: 3, cap: null }), "3/∞");
  assert.equal(fmt.edgeLabel({ depth: 0, cap: 0 }), "0/0");
});

test("saturation is a level by how full the edge is", () => {
  assert.equal(fmt.saturation({ depth: 0, cap: 10 }), "empty");
  assert.equal(fmt.saturation({ depth: 2, cap: 10 }), "low");
  assert.equal(fmt.saturation({ depth: 6, cap: 10 }), "mid");
  assert.equal(fmt.saturation({ depth: 9, cap: 10 }), "high");
  assert.equal(fmt.saturation({ depth: 10, cap: 10 }), "full");
  assert.equal(fmt.saturation({ depth: 500, cap: null }), "empty");
  assert.equal(fmt.saturation({ depth: 0, cap: 0, pendingPuts: 2 }), "full");
});

test("the inlay hint of a stage says what came in, how fast and how full its queue is", () => {
  const node = { in: 12400, rate: { in: 410.4, out: 400 } };
  const edges = [{ to: "a", depth: 47, cap: 50 }, { to: "b", depth: 1, cap: 5 }];
  assert.equal(fmt.inlayText("a", node, edges), "in 12.4k · 410/s · q 47/50");
  assert.equal(fmt.inlayText("src", { in: 5, rate: { in: 0, out: 2 } }, edges), "in 5 · 0/s");
  assert.equal(fmt.inlayText("a", { in: 1, rate: null }, [{ to: "a", depth: 0, cap: null }]), "in 1 · 0/s · q 0/∞");
});

test("a tooltip lists the counts, the rate, and the last error", () => {
  const lines = fmt.tooltipLines("parse", { kind: "map", state: "failed", workers: [1, 2], in: 10, out: 8, dropped: 1, errors: 2, rate: { in: 3.25, out: 2 }, lastError: { message: "boom", item: 7 } });
  assert.deepEqual(lines, ["parse (map) failed", "workers 1/2", "in 10 · out 8 · dropped 1", "rate 3.3/s in · 2/s out", "errors 2: boom"]);
  assert.deepEqual(fmt.tooltipLines("s", { kind: "source", state: "idle", workers: [0, 1], in: 0, out: 0, dropped: 0, errors: 0, rate: { in: 0, out: 0 }, lastError: null }).length, 4);
});

test("the diagnosis banner names the bottleneck and the reason", () => {
  assert.equal(fmt.diagnosisText({ bottleneck: "store", reason: "slow-consumer" }), "Stuck at store: slow consumer");
  assert.equal(fmt.diagnosisText(null), "");
});

test("an ended flow has a banner by how it ended", () => {
  assert.equal(fmt.endText({ status: "completed", final: true }), "Flow completed");
  assert.equal(fmt.endText({ status: "failed", final: true }), "Flow failed");
  assert.equal(fmt.endText({ status: "running", final: false }), "");
});

test("a state reads as table rows, for a drawing that cannot be patched", () => {
  const rows = fmt.stateRows({
    nodes: { a: { kind: "source", state: "running", workers: [1, 2], in: 5, out: 4, errors: 0 }, b: { kind: "map", state: "blocked-on-put", workers: [0, 0], in: 4, out: 0, errors: 2 } },
    edges: [{ from: "a", to: "b", port: "x", depth: 3, cap: 10 }, { from: "b", to: "a", port: null, depth: 0, cap: null }],
  });
  assert.deepEqual(rows.nodes, [["a", "source", "running", "1/2", "5", "4", "0"], ["b", "map", "blocked-on-put", "0/0", "4", "0", "2"]]);
  assert.deepEqual(rows.edges, [["a", "x", "b", "3/10"], ["b", "", "a", "0/∞"]]);
  assert.deepEqual(fmt.stateRows(null), { nodes: [], edges: [] });
});
