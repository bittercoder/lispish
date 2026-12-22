// Where a live flow's state comes from. A source has one interface, which the hub uses and knows nothing else of:
//   id, label, canControl
//   list()                    the flows: [{ id, name, status }]
//   graph(flowId)             the raw graph, as lispish/flowGraph and GET .../graph give it
//   control(flowId, action)   pause, resume, drain or stop
//   subscribe(flowId, onState, onConnection)   onState gets raw states; returns a function that stops it
//   onChange(listener)        the list may have changed; returns a function that stops it
//   dispose()
// There are two: a debug session, and a web host's flow endpoints.

const { normaliseFlowList } = require("./flowNormalise");
const { streamEvents } = require("./sse");

/** The flows of one Lispish debug session, from its lispish/flowState events and its requests (see debugFlows.js). */
function debugSource({ events, request, session }) {
  const last = new Map(); // the last state of each flow, so that a flow shown late shows its latest at once
  const changes = new Set();
  const listeners = new Set(); // { id, cb }
  const sub = events.onFlowState(({ session: s, state }) => {
    if (s !== session || !state) return;
    const first = !last.has(state.id) || last.get(state.id).status !== state.status;
    last.set(state.id, state);
    for (const l of [...listeners]) if (l.id === state.id) l.cb(state);
    if (first) for (const cb of [...changes]) cb();
  });
  return {
    id: `debug:${session.id}`,
    label: session.name ?? "Lispish debug session",
    canControl: true,
    // The event that made this source was sent before it listened, so it is handed over.
    seed(state) {
      if (state) last.set(state.id, state);
    },
    list: async () => normaliseFlowList(await request(session, "lispish/flows")),
    graph: (id) => request(session, "lispish/flowGraph", { id }),
    control: (id, action) => request(session, "lispish/flowControl", { id, action }),
    subscribe(id, cb) {
      const l = { id, cb };
      listeners.add(l);
      if (last.has(id)) cb(last.get(id));
      return () => listeners.delete(l);
    },
    onChange(cb) {
      changes.add(cb);
      return () => changes.delete(cb);
    },
    dispose() {
      sub.dispose();
      listeners.clear();
      changes.clear();
    },
  };
}

/** The flows of a service that serves the web host's endpoints (/_lispish/flows), with an optional bearer token. */
function httpSource({ baseUrl, token, fetch = globalThis.fetch, setInterval: every = setInterval, clearInterval: stopEvery = clearInterval, pollMs = 2000, stream = streamEvents }) {
  const root = baseUrl.replace(/\/+$/, "") + "/_lispish/flows";
  const headers = token ? { Authorization: `Bearer ${token}` } : {};
  const changes = new Set();
  let timer;

  async function call(path, init = {}) {
    const response = await fetch(root + path, { ...init, headers: { ...headers, ...init.headers } });
    if (!response.ok) {
      let message = "";
      try {
        message = (await response.json())?.error ?? "";
      } catch {
        // not JSON
      }
      throw new Error(`${response.status} ${message}`.trim());
    }
    return response.json();
  }

  return {
    id: `http:${baseUrl}`,
    label: baseUrl,
    canControl: true, // not known until a control is refused, with a 403, when control is not allowed
    list: async () => normaliseFlowList(await call("")),
    graph: (id) => call(`/${id}/graph`),
    control: (id, action) => call(`/${id}/control`, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ action }) }),
    subscribe(id, cb, onConnection = () => {}) {
      const handle = stream({
        url: `${root}/${id}/events?every=250`, headers, fetch, onState: onConnection,
        onEvent(e) {
          if (e.event !== "snapshot" && e.event !== "final") return;
          try {
            const raw = JSON.parse(e.data);
            cb(e.event === "final" ? { ...raw, final: true } : raw);
          } catch {
            // a line that is not JSON is skipped
          }
        },
      });
      return () => handle.stop();
    },
    onChange(cb) {
      changes.add(cb);
      timer ??= every(() => changes.forEach((c) => c()), pollMs);
      return () => {
        changes.delete(cb);
        if (!changes.size && timer !== undefined) (stopEvery(timer), (timer = undefined));
      };
    },
    dispose() {
      changes.clear();
      if (timer !== undefined) (stopEvery(timer), (timer = undefined));
    },
  };
}

module.exports = { debugSource, httpSource };
