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

/**
 * For each edge of a state, the id that Mermaid gives the drawn edge (L_<from>_<to>_<n>, n counting the edges between the
 * same two nodes from 0), or null. The edges of a state are matched to those of the text in order, per pair of nodes.
 */
export function edgeDataIds(graph, edges) {
  const lines = edgeLines(graph.mermaid);
  const taken = new Set();
  return edges.map((e) => {
    const from = graph.mermaidIds[e.from];
    const to = graph.mermaidIds[e.to];
    let n = 0;
    for (const [i, l] of lines.entries()) {
      if (l.from !== from || l.to !== to) continue;
      if (!taken.has(i)) return (taken.add(i), `L_${from}_${to}_${n}`);
      n++;
    }
    return null;
  });
}

/** What a diagram depends on: the same until a node or an edge is added, removed or moved. */
export function structureKey(graph) {
  return JSON.stringify([graph.mermaid, Object.entries(graph.mermaidIds ?? {})]);
}

const classesOf = (el) => (el.getAttribute("class") ?? "").split(/\s+/);
const isTag = (el, tag) => el.tagName?.toLowerCase() === tag;

/**
 * Finds the drawn parts in the svg that Mermaid made (13.x): every part is a g with a data-id, in the classes node,
 * edge (holding the line and an arrowhead) and edgeLabel (only where the text has a label), and cluster for a subflow.
 */
export function findParts(svg, graph) {
  const wanted = new Set(Object.values(graph.mermaidIds ?? {}));
  const nodes = new Map();
  const edges = new Map();
  const labels = new Map();
  for (const el of svg.querySelectorAll("[data-id]")) {
    const id = el.getAttribute("data-id");
    const classes = classesOf(el);
    if (classes.includes("node") && wanted.has(id)) nodes.set(id, el);
    else if (classes.includes("edge")) edges.set(id, { group: el, line: [...el.children].find((c) => isTag(c, "path") && !classesOf(c).includes("marker")), label: null });
    else if (classes.includes("edgeLabel")) labels.set(id, el);
  }
  for (const [id, label] of labels) if (edges.has(id)) edges.get(id).label = label;
  return { nodes, edges, doc: svg.ownerDocument };
}

/** True when the drawing has none of the nodes of the graph: Mermaid drew something other than was expected. */
export function isBlind(parts, graph) {
  return Object.keys(graph.mermaidIds ?? {}).length > 0 && parts.nodes.size === 0;
}

/** The colours of the classDefs of Mermaid text: { running: { fill, stroke, color } }. Mermaid bakes them in when it draws. */
export function classDefs(mermaid) {
  const defs = {};
  for (const m of String(mermaid).matchAll(/^\s*classDef\s+(\S+)\s+(\S+)\s*$/gm)) {
    defs[m[1]] = Object.fromEntries(m[2].split(",").map((kv) => kv.split(":")).filter((kv) => kv.length === 2));
  }
  return defs;
}

const SHAPES = ["rect", "polygon", "circle", "ellipse", "path"];
const OCCUPANCY = /^(.*?;\s*)?\d+\/(?:\d+|∞)$/;

/** The points that an SVG path's d attribute passes through (straight and curved alike: its numbers, in pairs). */
function pathEnds(d) {
  const n = (String(d).match(/-?\d+(?:\.\d+)?/g) ?? []).map(Number);
  return n.length >= 4 ? [[n[0], n[1]], [n[n.length - 2], n[n.length - 1]]] : null;
}

/**
 * A patcher for a drawn diagram. parts is what findParts gives: { nodes: Map(mermaidId to g), edges: Map(data-id to
 * { group, line, label }), doc }. apply(state) writes only what differs from what it wrote last, and gives the number of
 * writes. Mermaid bakes the colours of a node's class into the shapes it draws, so the patcher writes them too.
 */
export function createPatcher(parts, graph) {
  const idCache = new Map();
  const defs = classDefs(graph.mermaid);
  const bound = new Map(); // node id to { el, base, cls, badge, title, badgeText, tip }
  const edgeBound = new Map(); // data-id to { base, cls, text, lastIn, prefix, textEl, extra }

  const baseOf = (el) => classesOf(el).filter((c) => c && !STATE_CLASSES.includes(c) && !c.startsWith("lf-")).join(" ");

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

  function writeColours(b, stateCls) {
    const colours = defs[stateCls];
    if (!colours) return 0;
    let writes = 0;
    for (const child of b.el.children) {
      const tag = child.tagName?.toLowerCase();
      const style = tag === "text" && !classesOf(child).includes("lf-badge") ? (colours.color ? `fill:${colours.color}` : "")
        : SHAPES.includes(tag) ? [tag === "path" && child.getAttribute("fill") === "none" ? "" : colours.fill && `fill:${colours.fill}`, colours.stroke && `stroke:${colours.stroke}`].filter(Boolean).join(";")
        : "";
      if (style) (child.setAttribute("style", style), writes++);
    }
    return writes;
  }

  function writeClass(b, stateCls, cls) {
    if (b.cls === cls) return 0;
    b.cls = cls;
    b.el.setAttribute("class", cls);
    return 1 + writeColours(b, stateCls);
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
    const stateCls = stateClass(n.state);
    const cls = [b.base, stateCls, n.state === "failed" || (n.errors > 0 && n.lastError) ? "lf-failing" : ""].filter(Boolean).join(" ");
    let writes = writeClass(b, stateCls, cls);
    const total = n.workers?.[1] ?? 0;
    if (total > 0) writes += writeText(b, "badgeText", part(b, "text", "badge"), `${n.workers[0]}/${total}`);
    writes += writeText(b, "tip", part(b, "title", "title"), tooltipLines(id, n).join("\n"));
    return writes;
  }

  /** The text element of an edge's label: the one Mermaid drew, or one added at the middle of the line where it drew none. */
  function labelOf(dataId, e) {
    if (e.label) return e.label.querySelector("text");
    if (!parts.doc || !e.line) return null;
    const ends = pathEnds(e.line.getAttribute("d"));
    const el = parts.doc.createElementNS(SVG_NS, "text");
    el.setAttribute("class", "lf-edge-label");
    el.setAttribute("text-anchor", "middle");
    const mid = e.line.getPointAtLength?.(e.line.getTotalLength() / 2); // on the line, bent or not
    if (mid) (el.setAttribute("x", mid.x), el.setAttribute("y", mid.y - 4));
    else if (ends) (el.setAttribute("x", (ends[0][0] + ends[1][0]) / 2), el.setAttribute("y", (ends[0][1] + ends[1][1]) / 2 - 4));
    e.group.append(el);
    return el;
  }

  /** Keeps the box behind a label as wide as its text. */
  function fitBox(label, text) {
    const rect = label?.querySelector("rect");
    const box = text.getBBox?.();
    if (!rect || !box) return true;
    if (!box.width) return false; // a hidden webview measures nothing: try again at the next state
    const width = box.width + 16;
    rect.setAttribute("width", width);
    rect.setAttribute("x", box.x + box.width / 2 - width / 2);
    return true;
  }

  function applyEdges(edges) {
    const key = edges.map((e) => `${e.from}>${e.to}`).join(",");
    let ids = idCache.get(key);
    if (!ids) idCache.set(key, (ids = edgeDataIds(graph, edges)));
    let writes = 0;
    edges.forEach((e, i) => {
      const dataId = ids[i];
      const drawn = dataId && parts.edges.get(dataId);
      if (!drawn?.line) return;
      let b = edgeBound.get(dataId);
      if (!b) {
        const text = labelOf(dataId, drawn);
        const shown = text?.textContent ?? "";
        // A label that Mermaid drew reads "normal; 0/64" or "slide 10; 0/10" or "0/64": what comes before the occupancy stays.
        const prefix = OCCUPANCY.test(shown) ? (OCCUPANCY.exec(shown)[1] ?? "") : shown ? `${shown}; ` : "";
        edgeBound.set(dataId, (b = { base: baseOf(drawn.line), cls: null, text: null, lastIn: null, prefix, textEl: text }));
      }
      const pulse = b.lastIn !== null && (e.in ?? 0) > b.lastIn;
      b.lastIn = e.in ?? 0;
      const cls = [b.base, `lf-sat-${saturation(e)}`, pulse ? "lf-pulse" : ""].filter(Boolean).join(" ");
      if (b.cls !== cls) {
        b.cls = cls;
        drawn.line.setAttribute("class", cls);
        writes++;
      }
      const text = b.prefix + edgeLabel(e);
      if (b.textEl && b.text !== text) {
        b.text = text;
        b.textEl.textContent = text;
        b.fitted = fitBox(drawn.label, b.textEl);
        writes++;
      } else if (b.textEl && b.fitted === false) b.fitted = fitBox(drawn.label, b.textEl);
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

/** The id of the node of the graph that a drawn node stands for, by the data-id of its element (n_route gives route), or null. */
export function nodeIdOfElement(graph, mermaidId) {
  return Object.keys(graph.mermaidIds ?? {}).find((id) => graph.mermaidIds[id] === mermaidId) ?? null;
}
