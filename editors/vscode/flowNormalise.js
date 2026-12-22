// The shapes of a running flow's state and graph differ a little between where they come from: the debug adapter uses
// camelCase (lastError), the web host's endpoints the names of the map (last-error). Everything the panel and the hints
// use goes through here first, so that they read one shape. Pure; tested with node alone.

const ENDED = new Set(["completed", "stopped", "failed"]);

const pick = (o, camel, kebab) => o?.[camel] ?? o?.[kebab];
const num = (v) => (typeof v === "number" && Number.isFinite(v) ? v : 0);
const orNull = (v) => (v === undefined ? null : v);

function normaliseError(e) {
  if (e === null || e === undefined) return null;
  if (typeof e === "string") return { message: e };
  const out = { message: String(e.message ?? "") };
  for (const k of ["at", "item", "attempt"]) if (e[k] !== undefined) out[k] = e[k];
  return out;
}

function normaliseNode(n) {
  const w = Array.isArray(n?.workers) ? n.workers : [];
  return {
    kind: n?.kind ?? null, op: n?.op ?? null, state: typeof n?.state === "string" ? n.state : "idle",
    workers: [num(w[0]), num(w[1])],
    in: num(n?.in), out: num(n?.out), dropped: num(n?.dropped), errors: num(n?.errors),
    lastError: normaliseError(pick(n, "lastError", "last-error")),
    rate: { in: num(n?.rate?.in), out: num(n?.rate?.out) },
  };
}

function normaliseEdge(e) {
  return {
    from: e.from, to: e.to, port: orNull(e.port), into: orNull(e.into), buffer: orNull(e.buffer), overflow: orNull(e.overflow),
    depth: num(e.depth), cap: typeof e.cap === "number" ? e.cap : null,
    pendingPuts: num(pick(e, "pendingPuts", "pending-puts")), pendingTakes: num(pick(e, "pendingTakes", "pending-takes")),
    closed: e.closed === true, error: orNull(e.error), in: num(e.in), out: num(e.out), dropped: num(e.dropped),
  };
}

/** A flow's state (a debug adapter event body or an http snapshot) in the one shape, or null if it is not one. */
function normaliseState(raw, { final = false } = {}) {
  if (!raw || typeof raw !== "object") return null;
  const status = typeof raw.status === "string" ? raw.status : "running";
  const nodes = {};
  for (const [id, n] of Object.entries(raw.nodes ?? {})) nodes[id] = normaliseNode(n);
  return {
    id: orNull(raw.id), name: orNull(raw.name), status, at: num(raw.at),
    final: final || raw.final === true || ENDED.has(status),
    nodes,
    edges: Array.isArray(raw.edges) ? raw.edges.map(normaliseEdge) : [],
    diagnosis: raw.diagnosis ? { bottleneck: raw.diagnosis.bottleneck, reason: raw.diagnosis.reason } : null,
  };
}

/** { file, line } of "file:line", or null where the text is not a file (<input>) or has no line. */
function parseLoc(loc) {
  if (typeof loc !== "string") return null;
  const at = loc.lastIndexOf(":");
  const line = Number(loc.slice(at + 1));
  const file = loc.slice(0, at);
  if (at <= 0 || !Number.isInteger(line) || line < 1 || file.startsWith("<")) return null;
  return { file, line };
}

/**
 * Mermaid text made the same whatever the state was when it was asked for: without the class of each node and with a
 * placeholder label on every edge. The panel draws it once and patches the classes and labels, so what it draws must not
 * depend on them.
 */
function neutralMermaid(text) {
  return String(text)
    .split("\n")
    .map((line) => {
      const edge = /^(\s+\S+\s+)-->(?:\|(?:"[^"]*"|[^|]*)\|)?(\s+\S+\s*)$/.exec(line);
      if (edge) return `${edge[1]}-->|0/0|${edge[2]}`;
      return line.replace(/:::\w+\s*$/, "");
    })
    .join("\n");
}

/** A flow's graph (lispish/flowGraph or GET .../graph) as the panel draws and clicks it. */
function normaliseGraph(raw, { id = null } = {}) {
  return {
    id, name: raw.name ?? null,
    mermaid: neutralMermaid(raw.mermaid ?? ""),
    mermaidIds: raw.mermaidIds ?? {},
    nodes: (raw.nodes ?? []).map((n) => ({ id: n.id, kind: n.kind ?? null, label: n.label ?? n.id, loc: parseLoc(n.loc) })),
  };
}

/** The flows a source lists: { id, name, status } each. */
function normaliseFlowList(raw) {
  const list = Array.isArray(raw) ? raw : Array.isArray(raw?.flows) ? raw.flows : [];
  return list.map((f) => ({ id: f.id, name: f.name ?? String(f.id), status: f.status ?? "running" }));
}

module.exports = { normaliseState, normaliseGraph, normaliseFlowList, parseLoc, neutralMermaid };
