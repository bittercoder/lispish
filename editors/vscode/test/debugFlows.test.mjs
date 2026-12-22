import assert from "node:assert/strict";
import { test } from "node:test";
import flows from "../debugFlows.js";

test("a flowState event of a session is passed on to those who listen, with the session", () => {
  const events = flows.createFlowEvents();
  const seen = [];
  events.onFlowState((e) => seen.push(e));
  const tracker = flows.trackerFor(events, { id: "s1", type: "lispish" });
  tracker.onDidSendMessage({ type: "event", event: "lispish/flowState", body: { id: 1, name: "demo", status: "running", final: false } });
  assert.deepEqual(seen, [{ session: { id: "s1", type: "lispish" }, state: { id: 1, name: "demo", status: "running", final: false } }]);
});

test("other messages are not passed on", () => {
  const events = flows.createFlowEvents();
  const seen = [];
  events.onFlowState((e) => seen.push(e));
  const tracker = flows.trackerFor(events, { id: "s1" });
  tracker.onDidSendMessage({ type: "event", event: "output", body: {} });
  tracker.onDidSendMessage({ type: "response", command: "lispish/flows" });
  assert.deepEqual(seen, []);
});

test("a session that ends is told of, so that a view can drop its flows", () => {
  const events = flows.createFlowEvents();
  const ended = [];
  events.onSessionEnded((s) => ended.push(s.id));
  flows.trackerFor(events, { id: "s1" }).onExit(0, undefined);
  assert.deepEqual(ended, ["s1"]);
});

test("a flow is described for a pick by its name, status and size", () => {
  assert.deepEqual(flows.pickItem({ id: 3, name: "demo", status: "running", nodes: 3, diagnosis: null }), {
    label: "demo",
    description: "running",
    detail: "3 nodes",
    flow: { id: 3, name: "demo", status: "running", nodes: 3, diagnosis: null },
  });
  assert.equal(flows.pickItem({ id: 3, name: "demo", status: "running", nodes: 1, diagnosis: { bottleneck: "snk", reason: "blocked-sink" } }).detail, "1 node · stuck at snk (blocked-sink)");
});
