import assert from "node:assert/strict";
import { test } from "node:test";
import { createHub } from "../flowHub.js";
import { debugSource, httpSource } from "../flowSources.js";
import { createFlowEvents } from "../debugFlows.js";

const tick = () => new Promise((r) => setTimeout(r, 0));
const rawGraph = (nodes = ["a", "b"]) => ({
  name: "svc", mermaid: "flowchart LR\n" + nodes.map((n) => `  n_${n}["${n}"]:::idle`).join("\n") + "\n  n_a --> n_b",
  mermaidIds: Object.fromEntries(nodes.map((n) => [n, `n_${n}`])), nodes: nodes.map((id) => ({ id, kind: "map", label: id, loc: `/w/x.lsp:${id === "a" ? 3 : 4}` })),
});
const rawState = (o = {}) => ({ id: 1, name: "svc", status: "running", final: false, nodes: { a: { state: "running" }, b: { state: "idle" } }, edges: [], diagnosis: null, ...o });

function fakeSource(id = "s1", over = {}) {
  const subs = new Set(); const changes = new Set();
  const src = {
    id, label: id, canControl: true,
    flows: [{ id: 1, name: "svc", status: "running" }], graphs: { 1: rawGraph() }, controls: [],
    list: async () => src.flows,
    graph: async (flowId) => src.graphs[flowId],
    control: async (flowId, action) => { src.controls.push([flowId, action]); },
    subscribe: (flowId, cb) => { const s = { flowId, cb }; subs.add(s); return () => subs.delete(s); },
    onChange: (cb) => { changes.add(cb); return () => changes.delete(cb); },
    emit: (flowId, state) => subs.forEach((s) => s.flowId === flowId && s.cb(state)),
    changed: () => changes.forEach((c) => c()),
    subs, dispose() {},
    ...over,
  };
  return src;
}
const harness = (opts = {}) => { const posted = []; const hub = createHub({ post: (m) => posted.push(m), ...opts }); return { hub, posted, of: (t) => posted.filter((m) => m.type === t) }; };

test("a source's flows are listed to the panel, and the first running one is shown with its graph", async () => {
  const { hub, of } = harness();
  const src = fakeSource();
  await hub.addSource(src);
  await tick();
  assert.deepEqual(of("flows").at(-1).flows.map((f) => [f.key, f.name, f.status, f.source]), [["s1/1", "svc", "running", "s1"]]);
  assert.equal(of("flows").at(-1).selected, "s1/1");
  const g = of("graph").at(-1);
  assert.equal(g.key, "s1/1");
  assert.equal(g.canControl, true);
  assert.doesNotMatch(g.graph.mermaid, /:::/);
});

test("state from the source goes to the panel, normalised", async () => {
  const { hub, of } = harness();
  const src = fakeSource();
  await hub.addSource(src);
  await tick();
  src.emit(1, rawState({ status: "completed", final: true }));
  const s = of("state").at(-1);
  assert.equal(s.key, "s1/1");
  assert.equal(s.state.final, true);
  assert.equal(s.state.nodes.a.state, "running");
});

test("choosing another flow changes what is subscribed and drawn", async () => {
  const { hub, of } = harness();
  const src = fakeSource();
  src.flows = [{ id: 1, name: "svc", status: "running" }, { id: 2, name: "other", status: "running" }];
  src.graphs[2] = rawGraph(["a", "b", "c"]);
  await hub.addSource(src);
  await tick();
  await hub.select("s1/2");
  assert.equal(of("graph").at(-1).key, "s1/2");
  assert.deepEqual([...src.subs].map((s) => s.flowId), [2]);
});

test("a graph that changes mid-run is asked for again and drawn again", async () => {
  const { hub, of } = harness();
  const src = fakeSource();
  await hub.addSource(src);
  await tick();
  const before = of("graph").length;
  src.graphs[1] = rawGraph(["a", "b", "c"]);
  src.emit(1, rawState({ nodes: { a: { state: "running" }, b: { state: "idle" }, c: { state: "idle" } } }));
  await tick();
  assert.equal(of("graph").length, before + 1);
  assert.equal(of("graph").at(-1).graph.nodes.length, 3);
  src.emit(1, rawState({ nodes: { a: { state: "running" }, b: { state: "idle" }, c: { state: "idle" } } }));
  await tick();
  assert.equal(of("graph").length, before + 1); // the same ids are not asked for again
});

test("controls go to the source, and are refused when it cannot control", async () => {
  const { hub, of } = harness();
  const src = fakeSource();
  await hub.addSource(src);
  await tick();
  await hub.handle({ type: "control", action: "pause" });
  assert.deepEqual(src.controls, [[1, "pause"]]);
  await hub.handle({ type: "control", action: "explode" });
  assert.equal(src.controls.length, 1);
  src.control = async () => { throw new Error("403 control is not enabled"); };
  await hub.handle({ type: "control", action: "stop" });
  assert.match(of("notice").at(-1).text, /control is not enabled/);
});

test("when a session ends its flows are marked ended and the panel is told", async () => {
  const { hub, of } = harness();
  const src = fakeSource();
  await hub.addSource(src);
  await tick();
  hub.removeSource("s1");
  const last = of("flows").at(-1);
  assert.equal(last.flows[0].status, "ended");
  assert.match(of("notice").at(-1).text, /ended/);
});

test("with no flows the panel is told, and a flow that starts later is shown", async () => {
  const { hub, of } = harness();
  const src = fakeSource();
  src.flows = [];
  await hub.addSource(src);
  await tick();
  assert.deepEqual(of("flows").at(-1).flows, []);
  assert.equal(of("graph").length, 0);
  src.flows = [{ id: 5, name: "late", status: "running" }];
  src.graphs[5] = rawGraph();
  src.changed();
  await tick();
  assert.equal(of("graph").at(-1).key, "s1/5");
});

test("a source that fails to list or draw is reported, not thrown", async () => {
  const { hub, of } = harness();
  const src = fakeSource("bad", { list: async () => { throw new Error("connection refused"); } });
  await hub.addSource(src);
  await tick();
  assert.match(of("notice").at(-1).text, /connection refused/);
});

test("the live view of a node feeds the inlay hints, by the flow's name and the node's location", async () => {
  const { hub } = harness();
  const src = fakeSource();
  await hub.addSource(src);
  await tick();
  src.emit(1, rawState({ nodes: { a: { state: "running", in: 12400, rate: { in: 410, out: 410 } }, b: { state: "idle" } }, edges: [{ from: "a", to: "b", depth: 47, cap: 50 }] }));
  const live = hub.liveNodes();
  assert.equal(live.length, 2);
  const a = live.find((n) => n.nodeId === "a");
  assert.deepEqual([a.flowName, a.loc], ["svc", { file: "/w/x.lsp", line: 3 }]);
  assert.equal(a.node.in, 12400);
  assert.equal(a.edgesIn.length, 0);
  assert.equal(live.find((n) => n.nodeId === "b").edgesIn[0].depth, 47);
});

test("watching by name selects the matching running flow", async () => {
  const { hub, of } = harness({ autoSelect: false });
  const src = fakeSource();
  src.flows = [{ id: 1, name: "first", status: "running" }, { id: 2, name: "svc", status: "running" }];
  src.graphs[2] = rawGraph();
  await hub.addSource(src);
  await tick();
  assert.equal(await hub.watchByName("svc"), true);
  assert.equal(of("graph").at(-1).key, "s1/2");
  assert.equal(await hub.watchByName("nope"), false);
});

test("the debug source reads flowState events of its session only, and lists with the adapter's request", async () => {
  const events = createFlowEvents();
  const session = { id: "s1", name: "run" };
  const requests = [];
  const request = async (s, command, args) => { requests.push([command, args]); return command === "lispish/flows" ? { flows: [{ id: 1, name: "svc", status: "running", nodes: 2, diagnosis: null }] } : command === "lispish/flowGraph" ? rawGraph() : { id: 1, status: "paused" }; };
  const src = debugSource({ events, request, session });
  assert.deepEqual(await src.list(), [{ id: 1, name: "svc", status: "running" }]);
  const seen = [];
  const stop = src.subscribe(1, (s) => seen.push(s));
  events.fireFlowState({ session, state: rawState() });
  events.fireFlowState({ session: { id: "other" }, state: rawState() });
  events.fireFlowState({ session, state: rawState({ id: 2 }) });
  assert.equal(seen.length, 1);
  stop();
  events.fireFlowState({ session, state: rawState() });
  assert.equal(seen.length, 1);
  await src.control(1, "pause");
  assert.deepEqual(requests.at(-1), ["lispish/flowControl", { id: 1, action: "pause" }]);
  let changes = 0;
  src.onChange(() => changes++);
  events.fireFlowState({ session, state: rawState({ id: 9 }) });
  assert.equal(changes, 1);
});

test("the http source uses the endpoints with a bearer token, and only controls when control is allowed", async () => {
  const calls = [];
  const fetch = async (url, init = {}) => {
    calls.push([init.method ?? "GET", url, init.headers?.Authorization, init.body]);
    const json = url.endsWith("/graph") ? rawGraph() : url.endsWith("/control") ? { id: 1, status: "paused" } : [{ id: 1, name: "svc", status: "running" }];
    return { ok: true, status: 200, json: async () => json };
  };
  const src = httpSource({ baseUrl: "http://127.0.0.1:5000/", token: "s3cret", fetch, setInterval: () => 1, clearInterval() {} });
  assert.deepEqual(await src.list(), [{ id: 1, name: "svc", status: "running" }]);
  assert.equal((await src.graph(1)).name, "svc");
  await src.control(1, "pause");
  assert.deepEqual(calls.map((c) => [c[0], c[1], c[2]]), [
    ["GET", "http://127.0.0.1:5000/_lispish/flows", "Bearer s3cret"],
    ["GET", "http://127.0.0.1:5000/_lispish/flows/1/graph", "Bearer s3cret"],
    ["POST", "http://127.0.0.1:5000/_lispish/flows/1/control", "Bearer s3cret"],
  ]);
  assert.equal(calls[2][3], '{"action":"pause"}');
  const noToken = httpSource({ baseUrl: "http://h", fetch, setInterval: () => 1, clearInterval() {} });
  await noToken.list();
  assert.equal(calls.at(-1)[2], undefined);
});

test("an http error status is an error with the server's message", async () => {
  const fetch = async () => ({ ok: false, status: 403, json: async () => ({ error: "control is not enabled" }) });
  const src = httpSource({ baseUrl: "http://h", fetch, setInterval: () => 1, clearInterval() {} });
  await assert.rejects(() => src.control(1, "pause"), /403.*control is not enabled/);
});

test("a debug source seeded with the state that created it shows that state to a flow shown later", async () => {
  const events = createFlowEvents();
  const session = { id: "s1" };
  const src = debugSource({ events, request: async () => ({ flows: [] }), session });
  src.seed(rawState({ id: 4, status: "completed", final: true }));
  const seen = [];
  src.subscribe(4, (s) => seen.push(s.status));
  assert.deepEqual(seen, ["completed"]);
});

test("the list is posted again only when it has changed, and an error is told once", async () => {
  const { hub, of } = harness();
  const src = fakeSource();
  await hub.addSource(src);
  await tick();
  const before = of("flows").length;
  src.changed(); await tick();
  src.changed(); await tick();
  assert.equal(of("flows").length, before);
  src.flows = [{ id: 1, name: "svc", status: "completed" }];
  src.changed(); await tick();
  assert.equal(of("flows").length, before + 1);
  src.list = async () => { throw new Error("down"); };
  src.changed(); await tick();
  src.changed(); await tick();
  assert.equal(of("notice").filter((n) => /down/.test(n.text)).length, 1);
});

test("a source added again under its id shows its flows, though the one before it ended", async () => {
  const { hub, of } = harness();
  const first = fakeSource();
  await hub.addSource(first);
  await tick();
  hub.removeSource("s1");
  const again = fakeSource();
  await hub.addSource(again);
  await tick();
  assert.equal(of("graph").length, 2);
  assert.equal([...again.subs].length, 1);
});

test("a flow whose graph cannot be had does not keep a later flow from being shown", async () => {
  const { hub, of } = harness();
  const src = fakeSource();
  src.graph = async (id) => { if (id === 1) throw new Error("404"); return rawGraph(); };
  await hub.addSource(src);
  await tick();
  assert.equal(of("graph").length, 0);
  src.flows = [{ id: 1, name: "svc", status: "running" }, { id: 2, name: "new", status: "running" }];
  src.changed(); await tick();
  assert.equal(of("graph").at(-1).key, "s1/2");
});
