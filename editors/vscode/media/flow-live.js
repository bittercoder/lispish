// Runs inside the live flow panel. The extension sends it normalised messages (see flowHub.js): the list of flows, a
// graph, and the state of the flow. The graph is drawn once with the documentation site's Mermaid, and each state after
// that is patched onto the drawing by node id (flow-patch.js); Mermaid does not run again until the graph changes.
import { mermaidRenderer, scriptLoader } from "./lispish-visuals.js";
import { createPatcher, findParts, isBlind, nodeIdOfElement, structureKey } from "./flow-patch.js";
import { diagnosisText, endText, stateRows, tooltipLines } from "./flow-format.js";

const vscode = acquireVsCodeApi();
const mermaidUrl = document.querySelector("meta[name=mermaid-url]")?.content ?? new URL("./mermaid.min.js", import.meta.url).href;
const renderer = mermaidRenderer(scriptLoader(mermaidUrl, "mermaid"));
const dark = () => document.body.classList.contains("vscode-dark") || document.body.classList.contains("vscode-high-contrast");
const $ = (id) => document.getElementById(id);

let key = null; // the flow shown
let graph = null;
let drawnKey = null; // the structure that is drawn
let patcher = null;
let parts = null; // the drawn parts that the patcher writes to
let blind = false; // the drawing was not what the panel expects, so a table shows the state
let latest = null; // the newest state not yet patched
let state = null;
let frame = 0;
let drawing = 0;
let selected = null; // the id of the node chosen
let canControl = false;
let diagnosisBefore = "";

function setControls() {
  const live = state && !state.final;
  for (const action of ["pause", "resume", "drain", "stop"]) $(action).disabled = !(canControl && live);
}

function showFlows({ flows, selected: chosen }) {
  const picker = $("picker");
  picker.replaceChildren(
    ...flows.map((f) => {
      const o = document.createElement("option");
      o.value = f.key;
      o.textContent = `${f.name} (${f.status})`;
      return o;
    })
  );
  if (chosen) picker.value = chosen;
  picker.hidden = flows.length === 0;
  $("empty").hidden = flows.length > 0;
  $("main").hidden = flows.length === 0;
  if (!flows.length) clear();
}

function clear() {
  key = graph = patcher = parts = state = latest = null;
  blind = false;
  drawnKey = null;
  $("fallback").hidden = true;
  diagnosisBefore = "";
  $("diagram").replaceChildren();
  $("banner").hidden = true;
  setControls();
}

async function showGraph(message) {
  const sameFlow = message.key === key;
  key = message.key;
  graph = message.graph;
  canControl = message.canControl;
  const structure = structureKey(graph);
  if (sameFlow && structure === drawnKey && patcher) return setControls();
  if (!sameFlow) {
    state = latest = null;
    selected = null;
    $("notice").textContent = "";
    diagnosisBefore = "";
    $("detail").hidden = true;
    $("banner").hidden = true;
  }
  drawnKey = null; // set once it is drawn, so that a failed drawing is tried again
  patcher = parts = null;
  blind = false;
  const mine = ++drawing;
  try {
    const svg = await renderer.render(graph.mermaid, { theme: dark() ? "dark" : "light" });
    if (mine !== drawing) return; // a newer graph came while this drew
    $("diagram").replaceChildren(svg);
    drawnKey = structure;
    parts = findParts(svg, graph);
    blind = isBlind(parts, graph);
    $("fallback").hidden = !blind;
    $("notice").textContent = blind ? "This diagram is not in the form the panel expects, so the state is shown as a table." : "";
    patcher = createPatcher(parts, graph);
    if (state) latest = state;
    schedule();
  } catch (error) {
    if (mine === drawing) $("diagram").textContent = `Could not draw the graph: ${error.message ?? error}`;
  }
  setControls();
}

function showState(message) {
  if (message.key !== key) return;
  state = latest = message.state;
  schedule();
}

// States may come faster than they can be shown: only the newest is patched, once per frame.
function schedule() {
  if (!frame) frame = requestAnimationFrame(flush);
}

function flush() {
  frame = 0;
  if (!latest || !patcher) return;
  const s = latest;
  latest = null;
  patcher.apply(s);
  if (blind) showTable(s);
  banner(s);
  setControls();
  $("status").textContent = s.status;
  if (selected) showDetail(selected);
}

// Without nodes to patch, the state is still shown, as plain tables.
function showTable(s) {
  const rows = stateRows(s);
  const fill = (table, head, body) => {
    const th = document.createElement("tr");
    th.append(...head.map((h) => Object.assign(document.createElement("th"), { textContent: h })));
    table.replaceChildren(th, ...body.map((r) => {
      const tr = document.createElement("tr");
      tr.append(...r.map((c) => Object.assign(document.createElement("td"), { textContent: c })));
      return tr;
    }));
  };
  fill($("fallback-nodes"), ["node", "kind", "state", "workers", "in", "out", "errors"], rows.nodes);
  fill($("fallback-edges"), ["from", "port", "to", "queue"], rows.edges);
}

function banner(s) {
  const el = $("banner");
  const ended = endText(s);
  // A flow under load is often blocked for an instant, so a diagnosis is shown only once it holds in two states in a row.
  const diagnosis = diagnosisText(s.diagnosis);
  const text = ended || (diagnosis === diagnosisBefore ? diagnosis : "");
  diagnosisBefore = diagnosis;
  el.hidden = !text;
  el.textContent = text;
  el.className = ended ? (s.status === "failed" ? "failed" : "ended") : "";
}

function showDetail(id) {
  const node = state?.nodes[id];
  $("detail").hidden = !node;
  if (!node) return;
  $("detail-title").textContent = id;
  const lines = tooltipLines(id, node);
  if (node.lastError) {
    lines.push("", "last error:", node.lastError.message);
    if (node.lastError.item !== undefined) lines.push(`item: ${JSON.stringify(node.lastError.item)}`);
    if (node.lastError.attempt !== undefined) lines.push(`attempt: ${node.lastError.attempt}`);
  }
  $("detail-body").textContent = lines.join("\n");
}

function select(id) {
  const svg = $("diagram");
  svg.querySelectorAll("[data-selected]").forEach((e) => e.removeAttribute("data-selected"));
  selected = id;
  const mermaidId = graph?.mermaidIds[id];
  parts?.nodes.get(mermaidId)?.setAttribute("data-selected", "");
  showDetail(id);
}

function nodeAt(event) {
  const el = event.target.closest?.(".node");
  const mermaidId = el?.getAttribute("data-id");
  return mermaidId && graph ? nodeIdOfElement(graph, mermaidId) : null;
}

$("diagram").addEventListener("click", (event) => {
  const id = nodeAt(event);
  if (!id) return;
  select(id);
  vscode.postMessage({ type: "reveal", nodeId: id });
});
$("diagram").addEventListener("mousemove", (event) => {
  const id = nodeAt(event);
  const node = id && state?.nodes[id];
  const tip = $("tip");
  tip.hidden = !node;
  if (!node) return;
  tip.textContent = tooltipLines(id, node).join("\n");
  tip.style.left = `${event.clientX + 12}px`;
  tip.style.top = `${event.clientY + 12}px`;
});
$("diagram").addEventListener("mouseleave", () => ($("tip").hidden = true));
$("picker").addEventListener("change", () => vscode.postMessage({ type: "select", key: $("picker").value }));
for (const action of ["pause", "resume", "drain", "stop"]) $(action).addEventListener("click", () => vscode.postMessage({ type: "control", action }));

window.addEventListener("message", ({ data }) => {
  switch (data.type) {
    case "flows": return showFlows(data);
    case "graph": return showGraph(data);
    case "state": return showState(data);
    case "canControl": if (data.key === key) (canControl = data.enabled, setControls()); return;
    case "connection": $("status").textContent = data.state; return;
    case "notice": { const n = $("notice"); n.textContent = data.text; n.className = data.level === "info" ? "info" : ""; }
  }
});
vscode.postMessage({ type: "ready" });
