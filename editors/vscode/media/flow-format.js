// What a live flow's numbers read as: the class of a state, short counts, edge labels, hints and tooltips. Pure, so the
// panel's script, the extension (for its inlay hints) and the tests all use it.

const CLASSES = new Set(["idle", "running", "failed", "done"]);

/** The class of the diagram (the classDefs of flow/->mermaid) for the state of a node. */
export function stateClass(state) {
  if (typeof state === "string" && state.startsWith("blocked")) return "blocked";
  return CLASSES.has(state) ? state : "idle";
}

/** 12400 as 12.4k, 2500000 as 2.5M. */
export function formatCount(n) {
  const v = Number(n) || 0;
  const short = (x, unit) => `${Math.round(x * 10) / 10}${unit}`;
  if (v >= 1e6 || Math.round((v / 1e3) * 10) / 10 >= 1000) return short(v / 1e6, "M");
  if (v >= 1e3) return short(v / 1e3, "k");
  return String(Math.round(v));
}

const rounded = (n) => Math.round(Number(n) || 0);

/** depth/cap, the cap being ∞ for a queue that has none. */
export function edgeLabel(edge) {
  return `${edge.depth ?? 0}/${edge.cap ?? "∞"}`;
}

/** empty, low, mid, high or full: how much of its capacity an edge uses. A rendezvous with a put waiting is full. */
export function saturation(edge) {
  const depth = edge.depth ?? 0;
  if (edge.cap === null || edge.cap === undefined) return "empty";
  if (edge.cap === 0) return (edge.pendingPuts ?? 0) > 0 ? "full" : "empty";
  const r = depth / edge.cap;
  return r >= 1 ? "full" : r >= 0.8 ? "high" : r >= 0.5 ? "mid" : r > 0 ? "low" : "empty";
}

/** `in 12.4k · 410/s · q 47/50` for a stage; the queue is that of the edges into it (the fullest), and a source has none. */
export function inlayText(id, node, edges) {
  const parts = [`in ${formatCount(node.in)}`, `${rounded(node.rate?.in)}/s`];
  const into = edges.filter((e) => e.to === id);
  if (into.length) {
    const fullest = into.reduce((a, b) => ((b.cap ? b.depth / b.cap : 0) > (a.cap ? a.depth / a.cap : 0) ? b : a));
    parts.push(`q ${edgeLabel(fullest)}`);
  }
  return parts.join(" · ");
}

const rate = (r) => `${Math.round((Number(r) || 0) * 10) / 10}`;

/** The lines of the tooltip of a node. */
export function tooltipLines(id, node) {
  const lines = [
    `${id} (${node.kind ?? "node"}) ${node.state}`,
    `workers ${node.workers?.[0] ?? 0}/${node.workers?.[1] ?? 0}`,
    `in ${node.in} · out ${node.out} · dropped ${node.dropped}`,
    `rate ${rate(node.rate?.in)}/s in · ${rate(node.rate?.out)}/s out`,
  ];
  if (node.errors > 0) lines.push(`errors ${node.errors}${node.lastError ? `: ${node.lastError.message}` : ""}`);
  return lines;
}

/** "Stuck at store: slow consumer", or nothing if the flow is not stuck. */
export function diagnosisText(diagnosis) {
  if (!diagnosis) return "";
  return `Stuck at ${diagnosis.bottleneck}: ${String(diagnosis.reason).replace(/-/g, " ")}`;
}

/** The banner of a flow that has ended. */
export function endText(state) {
  return state?.final ? `Flow ${state.status}` : "";
}

/** A state as rows of strings, for the table that stands in for a drawing that cannot be patched. */
export function stateRows(state) {
  return {
    nodes: Object.entries(state?.nodes ?? {}).map(([id, n]) => [id, n.kind ?? "", n.state, `${n.workers?.[0] ?? 0}/${n.workers?.[1] ?? 0}`, String(n.in ?? 0), String(n.out ?? 0), String(n.errors ?? 0)]),
    edges: (state?.edges ?? []).map((e) => [e.from, e.port ?? "", e.to, edgeLabel(e)]),
  };
}
