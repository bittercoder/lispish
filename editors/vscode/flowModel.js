// The parts of the flow graph panel that need nothing from VS Code, so that they can be tested with node alone.

const crypto = require("crypto");
const fs = require("fs");
const path = require("path");

/** A random string for a Content-Security-Policy nonce. */
function makeNonce() {
  return crypto.randomBytes(16).toString("base64url");
}

/**
 * The page of the panel. Scripts run only with its nonce or from the extension's own files (cspSource); nothing is
 * fetched from elsewhere. Styles may be inline because Mermaid writes a style element into each diagram it draws.
 */
function panelHtml({ nonce, cspSource, viewUri, mermaidUri = "", title = "Flow graph" }) {
  const csp = [
    "default-src 'none'",
    `script-src 'nonce-${nonce}' ${cspSource}`,
    `style-src ${cspSource} 'unsafe-inline'`,
    `img-src ${cspSource} data:`,
    `font-src ${cspSource}`,
  ].join("; ");
  return `<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="${csp}">
<meta name="mermaid-url" content="${escapeHtml(mermaidUri)}">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>${escapeHtml(title)}</title>
<style>
  body { font-family: var(--vscode-font-family); color: var(--vscode-foreground); padding: 0.5rem 1rem; }
  #problems { color: var(--vscode-errorForeground); margin: 0 0 0.5rem; padding-left: 1.2rem; }
  #problems li.warning { color: var(--vscode-editorWarning-foreground); }
  #diagram .node { cursor: pointer; }
  #empty { color: var(--vscode-descriptionForeground); }
</style>
</head>
<body>
<h3 id="title"></h3>
<ul id="problems"></ul>
<div id="diagram" role="img" aria-label="Flow graph"></div>
<p id="empty" hidden>No flow or pipeline form here.</p>
<script type="module" nonce="${nonce}" src="${viewUri}"></script>
</body>
</html>`;
}

function escapeHtml(text) {
  return String(text).replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c]);
}

/** The Mermaid id in the id of an element that Mermaid draws for a node: flowchart-n_route-12 gives n_route. */
function mermaidIdOfElement(elementId) {
  const match = /^flowchart-(.+)-\d+$/.exec(elementId ?? "");
  return match ? match[1] : null;
}

/** The node of a graph (as lispish/flowGraph gives it) that a drawn element stands for, or null. */
function nodeForElement(graph, elementId) {
  const mermaidId = mermaidIdOfElement(elementId);
  if (!graph || !mermaidId) return null;
  const id = Object.keys(graph.mermaidIds ?? {}).find((key) => graph.mermaidIds[key] === mermaidId);
  return graph.nodes.find((node) => node.id === id) ?? null;
}

/** Wraps a function so that it runs once, after calls have stopped for delay milliseconds. */
function debounce(fn, delay, timers = { set: setTimeout, clear: clearTimeout }) {
  let pending;
  const debounced = (...args) => {
    timers.clear(pending);
    pending = timers.set(() => fn(...args), delay);
  };
  debounced.cancel = () => timers.clear(pending);
  return debounced;
}

/** The message that the extension sends a panel to show a graph. Live state (a later package) is another type, "state". */
function graphMessage(graph) {
  return graph
    ? { type: "graph", name: graph.name, kind: graph.kind, mermaid: graph.mermaid, problems: graph.problems }
    : { type: "graph", name: null, kind: null, mermaid: null, problems: [] };
}

/** What the panel draws with, copied from where the repository keeps it into the extension's media folder. */
const MEDIA = [
  ["src/Lispish.Site/vendor/mermaid/mermaid.min.js", "mermaid.min.js"],
  ["src/Lispish.Site/vendor/mermaid/LICENSE", "mermaid.LICENSE"],
  ["src/Lispish.Wasm/wwwroot/lispish-visuals.js", "lispish-visuals.js"],
];

/**
 * Makes sure the media folder has the files of MEDIA: the Mermaid that the documentation site vendors, with its licence,
 * and the site's renderer module, so that the panel and the site draw alike. From a checkout they are copied from
 * repoRoot; a packaged extension has them already (run scripts/vendor-media.js before packaging). Gives the names it lacks.
 */
function vendorMedia(repoRoot, mediaDir, files = fs) {
  const missing = [];
  files.mkdirSync(mediaDir, { recursive: true });
  for (const [from, to] of MEDIA) {
    const target = path.join(mediaDir, to);
    const source = path.join(repoRoot, from);
    if (files.existsSync(source)) files.copyFileSync(source, target);
    else if (!files.existsSync(target)) missing.push(to);
  }
  return missing;
}

module.exports = { vendorMedia, MEDIA, makeNonce, panelHtml, mermaidIdOfElement, nodeForElement, debounce, graphMessage, escapeHtml };
