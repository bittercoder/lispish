// Applies the live state of a flow to the diagram that Mermaid has drawn, by patching the nodes and edges that changed.
// The diagram is drawn once; nothing here runs Mermaid. It needs only what a DOM element has (getAttribute, setAttribute,
// textContent, querySelector and, to add parts, createElementNS), so a fake one can test it.
import { edgeLabel, saturation, stateClass, tooltipLines } from "./flow-format.js";

const SVG_NS = "http://www.w3.org/2000/svg";
const STATE_CLASSES = ["idle", "running", "blocked", "failed", "done"];

/** The edges of Mermaid text, as the Mermaid ids at their ends, in the order they are written (and so drawn). */
export function edgeLines(mermaid) {
  const edges = [];
  for (const line of String(mermaid).split("\n")) {
    const m = /^\s+(\S+)\s+-->(?:\|(?:"[^"]*"|[^|]*)\|)?\s+(\S+)\s*$/.exec(line);
    if (m) edges.push({ from: m[1], to: m[2] });
  }
  return edges;
}

/** For each edge of a state, the index among the drawn edges (or -1): the first not yet taken that joins the same nodes. */
export function edgeSlots(graph, edges) {
  const lines = edgeLines(graph.mermaid);
  const taken = new Set();
  return edges.map((e) => {
    const from = graph.mermaidIds[e.from];
    const to = graph.mermaidIds[e.to];
    const slot = lines.findIndex((l, i) => !taken.has(i) && l.from === from && l.to === to);
    if (slot >= 0) taken.add(slot);
    return slot;
  });
}

/** What a diagram depends on: the same until a node or an edge is added, removed or moved. */
export function structureKey(graph) {
  return JSON.stringify([graph.mermaid, Object.entries(graph.mermaidIds ?? {})]);
}

/** Finds the drawn parts in the svg that Mermaid made. */
export function findParts(svg, graph) {
  const nodes = new Map();
  for (const mermaidId of Object.values(graph.mermaidIds ?? {})) {
    const el = svg.querySelector(`[id^="flowchart-${mermaidId}-"]`);
    if (el) nodes.set(mermaidId, el);
  }
  return {
    nodes,
    edgePaths: [...new Set(svg.querySelectorAll(".edgePaths path, path.flowchart-link"))],
    edgeLabels: [...svg.querySelectorAll(".edgeLabels > .edgeLabel")],
    doc: svg.ownerDocument,
  };
}

/** The element that holds the text of an edge's label. */
const labelText = (label) => label.querySelector("p") ?? label.querySelector("span") ?? label.querySelector("tspan") ?? label.querySelector("text") ?? label;

/**
 * A patcher for a drawn diagram. parts is { nodes: Map(mermaidId to element), edgePaths, edgeLabels, doc }. apply(state)
 * writes only what differs from what it wrote last, and gives the number of writes.
 */
export function createPatcher(parts, graph) {
  const slotCache = new Map();
  const bound = new Map(); // node id to { el, base, cls, badge, title, badgeText, tip }
  const edgeBound = []; // slot to { base, cls, label, text, lastIn }

  const baseOf = (el) => (el.getAttribute("class") ?? "").split(/\s+/).filter((c) => c && !STATE_CLASSES.includes(c) && !c.startsWith("lf-")).join(" ");

  function bindNode(id) {
    const el = parts.nodes.get(graph.mermaidIds?.[id]);
    if (!el) return null;
    const b = { el, base: baseOf(el), cls: null, badge: null, title: null, badgeText: null, tip: null };
    bound.set(id, b);
    return b;
  }

  function part(b, tag, name) {
    if (b[name] || !parts.doc) return b[name];
    const el = parts.doc.createElementNS(SVG_NS, tag);
    if (tag === "text") {
      el.setAttribute("class", "lf-badge");
      const box = b.el.getBBox?.(); // the top right corner, where the node's own label is not
      if (box) (el.setAttribute("x", box.x + box.width - 2), el.setAttribute("y", box.y + 12));
    }
    b.el.append(el);
    b[name] = el;
    return el;
  }

  function writeClass(b, cls) {
    if (b.cls === cls) return 0;
    b.cls = cls;
    b.el.setAttribute("class", cls);
    return 1;
  }

  function writeText(b, key, el, text) {
    if (!el || b[key] === text) return 0;
    b[key] = text;
    el.textContent = text;
    return 1;
  }

  function applyNode(id, n) {
    const b = bound.get(id) ?? bindNode(id);
    if (!b) return 0;
    const cls = [b.base, stateClass(n.state), n.state === "failed" || (n.errors > 0 && n.lastError) ? "lf-failing" : ""].filter(Boolean).join(" ");
    let writes = writeClass(b, cls);
    const total = n.workers?.[1] ?? 0;
    if (total > 0) writes += writeText(b, "badgeText", part(b, "text", "badge"), `${n.workers[0]}/${total}`);
    writes += writeText(b, "tip", part(b, "title", "title"), tooltipLines(id, n).join("\n"));
    return writes;
  }

  function applyEdges(edges) {
    const key = edges.length;
    let slots = slotCache.get(key);
    if (!slots) slotCache.set(key, (slots = edgeSlots(graph, edges)));
    let writes = 0;
    edges.forEach((e, i) => {
      const slot = slots[i];
      const path = parts.edgePaths[slot];
      if (slot < 0 || !path) return;
      const b = (edgeBound[slot] ??= { base: baseOf(path), cls: null, text: null, lastIn: null });
      const pulse = b.lastIn !== null && (e.in ?? 0) > b.lastIn;
      b.lastIn = e.in ?? 0;
      const cls = [b.base, `lf-sat-${saturation(e)}`, pulse ? "lf-pulse" : ""].filter(Boolean).join(" ");
      if (b.cls !== cls) {
        b.cls = cls;
        path.setAttribute("class", cls);
        writes++;
      }
      const label = parts.edgeLabels[slot];
      const text = edgeLabel(e);
      if (label && b.text !== text) {
        b.text = text;
        labelText(label).textContent = text;
        writes++;
      }
    });
    return writes;
  }

  return {
    apply(state) {
      let writes = 0;
      for (const [id, n] of Object.entries(state.nodes ?? {})) writes += applyNode(id, n);
      writes += applyEdges(state.edges ?? []);
      return writes;
    },
  };
}

/** The id of the node of the graph that a drawn element stands for (flowchart-n_route-12 gives route), or null. */
export function nodeIdOfElement(graph, elementId) {
  const mermaidId = /^flowchart-(.+)-\d+$/.exec(elementId ?? "")?.[1];
  if (!mermaidId) return null;
  return Object.keys(graph.mermaidIds ?? {}).find((id) => graph.mermaidIds[id] === mermaidId) ?? null;
}
