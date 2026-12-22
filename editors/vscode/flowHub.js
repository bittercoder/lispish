// The model behind the live flow panel: sources of flows (flowSources.js), the flow that is shown, and the messages the
// panel's webview is sent. It needs nothing from VS Code, so node tests drive it with fake sources.
//
// Messages to the webview:
//   { type: "flows", flows: [{ key, name, status, source }], selected }   what can be shown, and what is
//   { type: "graph", key, graph, canControl }                             draw this (once; again only when it changes)
//   { type: "state", key, state }                                         patch the drawing with this
//   { type: "notice", level, text }                                       something to tell: a failure, a session's end
//   { type: "connection", state }                                         an http stream's state: connected, reconnecting...
//   { type: "canControl", key, enabled }                                  whether the toolbar's controls may be used
// Messages from it (hub.handle): ready, select { key }, control { action }.

const { normaliseGraph, normaliseState } = require("./flowNormalise");

const ACTIONS = new Set(["pause", "resume", "drain", "stop"]);
const ENDED_BY_US = "ended";

const idsOf = (ids) => [...ids].sort().join("\u0000");

function createHub({ post, autoSelect = true, onFlowSeen = () => {}, onLive = () => {} }) {
  const sources = new Map(); // id to { source, stops: [], flows: [] }
  const flows = new Map(); // key to { key, name, status, source, flowId }
  const seen = new Set();
  const broken = new Set(); // flows whose graph could not be had, which are not chosen by themselves again
  let current = null; // { key, source, flowId, graph, ids, state, unsubscribe, noControl }
  let generation = 0; // a graph that comes back after another flow was chosen is dropped

  const notice = (text, level = "error") => post({ type: "notice", level, text });
  const told = new Map(); // source id to the last failure told of it, so a poll that keeps failing says so once
  let posted = ""; // the last list posted, which is not posted again while it is the same
  const keyOf = (source, id) => `${source.id}/${id}`;
  const postFlows = (force = false) => {
    const message = { type: "flows", flows: [...flows.values()], selected: current?.key ?? null };
    const text = JSON.stringify(message);
    if (force || text !== posted) post(message);
    posted = text;
  };

  async function refresh(entry) {
    const { source } = entry;
    let list;
    try {
      list = await source.list();
    } catch (error) {
      const text = `${source.label}: ${error.message ?? error}`;
      if (told.get(source.id) !== text) notice(text);
      told.set(source.id, text);
      return;
    }
    told.delete(source.id);
    if (!sources.has(source.id)) return;
    for (const [key, f] of flows) if (f.source === source.id && f.status !== ENDED_BY_US) flows.delete(key);
    for (const f of list) {
      const key = keyOf(source, f.id);
      flows.set(key, { key, name: f.name, status: f.status, source: source.id, flowId: f.id });
      if (!seen.has(key)) {
        seen.add(key);
        onFlowSeen(flows.get(key));
      }
    }
    for (const key of broken) if (!flows.has(key)) broken.delete(key);
    const mine = [...flows.values()].filter((f) => f.source === source.id && !broken.has(f.key));
    const pick = (!current || current.dead) && autoSelect ? mine.find((f) => f.status === "running") ?? mine[0] : null;
    if (pick) await select(pick.key);
    else postFlows();
  }

  async function select(key) {
    const f = flows.get(key);
    const entry = f && sources.get(f.source);
    if (!entry) return;
    current?.unsubscribe?.();
    const mine = ++generation;
    current = { key, source: entry.source, flowId: f.flowId, graph: null, ids: "", state: null, unsubscribe: null, noControl: false };
    const here = current;
    let raw;
    try {
      raw = await entry.source.graph(f.flowId);
    } catch (error) {
      if (mine === generation) (current = null, broken.add(key), notice(`${f.name} has ended or could not be read: ${error.message ?? error}`));
      return;
    }
    if (mine !== generation) return;
    if (!raw) return (current = null, broken.add(key), notice(`${f.name} has no graph.`));
    setGraph(here, raw);
    postFlows();
    here.unsubscribe = entry.source.subscribe(f.flowId, (s) => onState(here, s), (state) => {
      if (here !== current) return;
      post({ type: "connection", state });
      if (state === "gone" || state === "unauthorised") {
        notice(state === "gone" ? `${f.name} is no longer served.` : "The bearer token was refused.");
        post({ type: "canControl", key, enabled: false });
      }
    });
  }

  function setGraph(c, raw) {
    c.graph = normaliseGraph(raw, { id: c.flowId });
    c.ids = idsOf(c.graph.nodes.map((n) => n.id));
    postGraph(c);
  }

  function postGraph(c) {
    post({ type: "graph", key: c.key, graph: c.graph, canControl: c.source.canControl && !c.noControl });
  }

  async function onState(c, raw) {
    const state = normaliseState(raw);
    if (!state || c !== current) return;
    c.state = state;
    const f = flows.get(c.key);
    if (f && f.status !== state.status) {
      f.status = state.status;
      postFlows();
    }
    const ids = idsOf(Object.keys(state.nodes));
    if (ids !== c.ids && !c.fetching) {
      // The graph is not the one that was drawn (a node that came or went): draw it again.
      c.fetching = true;
      try {
        const graph = await c.source.graph(c.flowId);
        if (graph && c === current) setGraph(c, graph);
        else c.ids = ids;
      } catch {
        c.ids = ids; // it has ended; the state is what there is
      } finally {
        c.fetching = false;
      }
    }
    if (c !== current) return;
    post({ type: "state", key: c.key, state });
    onLive();
  }

  return {
    async addSource(source) {
      // Flows of an earlier source of this id, which ended, are not kept beside the new ones.
      for (const [key, f] of flows) if (f.source === source.id) (flows.delete(key), seen.delete(key), broken.delete(key));
      const entry = { source, stop: source.onChange(() => refresh(entry)) };
      sources.set(source.id, entry);
      await refresh(entry);
    },

    removeSource(id) {
      const entry = sources.get(id);
      if (!entry) return;
      entry.stop();
      entry.source.dispose?.();
      sources.delete(id);
      for (const f of flows.values()) if (f.source === id) f.status = ENDED_BY_US;
      if (current?.source.id === id) {
        current.unsubscribe?.();
        current.unsubscribe = null;
        current.dead = true; // the next source may take its place
        if (current.state) current.state = { ...current.state, final: true, status: current.state.final ? current.state.status : ENDED_BY_US };
        post({ type: "state", key: current.key, state: current.state ?? { status: ENDED_BY_US, final: true, nodes: {}, edges: [], diagnosis: null } });
      }
      postFlows();
      notice(`${entry.source.label} has ended.`, "info");
      onLive();
    },

    select,

    /** Shows the running flow of this name, if any. */
    async watchByName(name) {
      const match = [...flows.values()].filter((f) => f.name === name);
      const f = match.find((m) => m.status === "running") ?? match[0];
      if (!f) return false;
      await select(f.key);
      return true;
    },

    async handle(message) {
      if (message.type === "ready") {
        postFlows(true);
        if (current?.graph) {
          postGraph(current);
          if (current.state) post({ type: "state", key: current.key, state: current.state });
        }
      } else if (message.type === "select") await select(message.key);
      else if (message.type === "control") {
        if (!current || !ACTIONS.has(message.action)) return;
        if (!current.source.canControl || current.noControl) return notice("This flow cannot be controlled from here.");
        try {
          await current.source.control(current.flowId, message.action);
        } catch (error) {
          const text = String(error.message ?? error);
          if (/\b403\b/.test(text)) {
            current.noControl = true;
            post({ type: "canControl", key: current.key, enabled: false });
          }
          notice(`${message.action} failed: ${text}`);
        }
      }
    },

    /** Where a node of the flow shown is written, or null. */
    nodeLoc: (nodeId) => current?.graph?.nodes.find((n) => n.id === nodeId)?.loc ?? null,

    hasFlows: () => flows.size > 0,
    selectedName: () => (current ? flows.get(current.key)?.name ?? null : null),

    /** The nodes of the flow shown while it is live, for hints beside the code: { flowName, nodeId, loc, node, edgesIn }. */
    liveNodes() {
      if (!current?.graph || !current.state || current.state.final) return [];
      const name = flows.get(current.key)?.name ?? current.graph.name;
      const into = new Map();
      for (const e of current.state.edges) into.set(e.to, [...(into.get(e.to) ?? []), e]);
      return current.graph.nodes.map((g) => ({
        flowName: name, nodeId: g.id, loc: g.loc, node: current.state.nodes[g.id], edgesIn: into.get(g.id) ?? [],
      })).filter((n) => n.node);
    },

    dispose() {
      current?.unsubscribe?.();
      for (const entry of sources.values()) (entry.stop(), entry.source.dispose?.());
      sources.clear();
      current = null;
    },
  };
}

module.exports = { createHub };
