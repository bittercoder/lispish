import assert from "node:assert/strict";
import { test } from "node:test";
import n from "../flowNormalise.js";

const dapState = {
  id: 3, name: "svc", status: "running", at: 1, final: false,
  nodes: { src: { kind: "source", op: "source", state: "running", workers: [1, 1], in: 10, out: 10, dropped: 0, errors: 0, lastError: null, rate: { in: 2.5, out: 2.5 } },
           w: { kind: "map", op: "map", state: "blocked-on-put", workers: [2, 4], in: 9, out: 8, dropped: 1, errors: 1, lastError: { at: 5, message: "bad", item: 3, attempt: 1 }, rate: { in: 1, out: 1 } } },
  edges: [{ from: "src", to: "w", port: null, into: null, buffer: "fixed", overflow: null, depth: 3, cap: 8, pendingPuts: 1, pendingTakes: 0, closed: false, error: null, in: 10, out: 7, dropped: 0 }],
  diagnosis: { bottleneck: "w", reason: "slow-consumer" },
};
const httpState = {
  id: 3, name: "svc", status: "running", at: 1,
  nodes: { src: { kind: "source", op: "source", state: "running", workers: [1, 1], in: 10, out: 10, dropped: 0, errors: 0, "last-error": null, rate: { in: 2.5, out: 2.5 } },
           w: { kind: "map", op: "map", state: "blocked-on-put", workers: [2, 4], in: 9, out: 8, dropped: 1, errors: 1, "last-error": { at: 5, message: "bad", item: 3, attempt: 1 }, rate: { in: 1, out: 1 } } },
  edges: [{ from: "src", to: "w", port: null, into: null, buffer: "fixed", overflow: null, depth: 3, cap: 8, "pending-puts": 1, "pending-takes": 0, closed: false, error: null, in: 10, out: 7, dropped: 0 }],
  diagnosis: { bottleneck: "w", reason: "slow-consumer" },
};

test("a debug adapter state and an http snapshot normalise to the same thing", () => {
  const a = n.normaliseState(dapState);
  const b = n.normaliseState(httpState);
  assert.deepEqual(a, b);
  assert.equal(a.nodes.w.lastError.message, "bad");
  assert.equal(a.edges[0].pendingPuts, 1);
  assert.deepEqual(a.diagnosis, { bottleneck: "w", reason: "slow-consumer" });
  assert.equal(a.final, false);
});

test("a flow that has ended is final, by its flag or its status", () => {
  assert.equal(n.normaliseState({ ...dapState, status: "completed", final: true }).final, true);
  assert.equal(n.normaliseState({ ...httpState, status: "stopped" }).final, true);
  assert.equal(n.normaliseState(httpState, { final: true }).final, true);
});

test("missing and odd values are made safe", () => {
  const s = n.normaliseState({ id: 1, status: "running", nodes: { x: { state: "idle", workers: null, lastError: "plain text" } }, edges: null });
  assert.deepEqual(s.edges, []);
  assert.deepEqual(s.nodes.x.workers, [0, 0]);
  assert.deepEqual(s.nodes.x.lastError, { message: "plain text" });
  assert.equal(s.nodes.x.in, 0);
  assert.deepEqual(s.nodes.x.rate, { in: 0, out: 0 });
  assert.equal(n.normaliseState(null), null);
  assert.equal(n.normaliseState("junk"), null);
});

test("a graph loses its states and labels, so it is drawn once whatever it was when asked", () => {
  const mermaid = ["flowchart LR", '  n_a(["a<br/>x"]):::running', '  n_b["b<br/>y"]:::blocked', '  n_a -->|"47/50"| n_b', "  n_a --> n_b", "  classDef idle fill:#eee"].join("\n");
  const g = n.normaliseGraph({ name: "svc", mermaid, mermaidIds: { a: "n_a", b: "n_b" }, nodes: [{ id: "a", kind: "source", label: "a", loc: "/w/x.lsp:3" }, { id: "b", kind: "map", label: "b", loc: null }] }, { id: 7 });
  assert.equal(g.mermaid, ["flowchart LR", '  n_a(["a<br/>x"])', '  n_b["b<br/>y"]', "  n_a -->|0/0| n_b", "  n_a -->|0/0| n_b", "  classDef idle fill:#eee"].join("\n"));
  assert.equal(g.id, 7);
  assert.deepEqual(g.nodes[0], { id: "a", kind: "source", label: "a", loc: { file: "/w/x.lsp", line: 3 } });
  assert.equal(g.nodes[1].loc, null);
});

test("a location is a file and a line, and none for text that is not in a file", () => {
  assert.deepEqual(n.parseLoc("src/a.lsp:12"), { file: "src/a.lsp", line: 12 });
  assert.deepEqual(n.parseLoc("C:\\w\\a.lsp:4"), { file: "C:\\w\\a.lsp", line: 4 });
  assert.equal(n.parseLoc("<input>:4"), null);
  assert.equal(n.parseLoc(null), null);
  assert.equal(n.parseLoc("nolinehere"), null);
});

test("flow lists from the debug adapter and from http read alike", () => {
  assert.deepEqual(n.normaliseFlowList({ flows: [{ id: 1, name: "a", status: "running", nodes: 3, diagnosis: null }] }), [{ id: 1, name: "a", status: "running" }]);
  assert.deepEqual(n.normaliseFlowList([{ id: 2, name: "b", status: "completed" }]), [{ id: 2, name: "b", status: "completed" }]);
  assert.deepEqual(n.normaliseFlowList(null), []);
});
