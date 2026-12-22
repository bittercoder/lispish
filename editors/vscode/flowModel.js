// The parts of the flow graph panel that need nothing from VS Code, so that they can be tested with node alone.

const crypto = require("crypto");
const fs = require("fs");
const path = require("path");

/** A random string for a Content-Security-Policy nonce. */
function makeNonce() {
  return crypto.randomBytes(16).toString("base64url");
}

/** The policy of both panels' pages: scripts only with the nonce or from the extension's files, nothing from elsewhere. */
function contentSecurityPolicy(nonce, cspSource) {
  return [
    "default-src 'none'",
    `script-src 'nonce-${nonce}' ${cspSource}`,
    `style-src ${cspSource} 'unsafe-inline'`,
    `img-src ${cspSource} data:`,
    `font-src ${cspSource}`,
  ].join("; ");
}

/**
 * The page of the panel. Scripts run only with its nonce or from the extension's own files (cspSource); nothing is
 * fetched from elsewhere. Styles may be inline because Mermaid writes a style element into each diagram it draws.
 */
function panelHtml({ nonce, cspSource, viewUri, mermaidUri = "", title = "Flow graph" }) {
  const csp = contentSecurityPolicy(nonce, cspSource);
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

/**
 * The page of the live panel: a toolbar (the flow picker and the controls), a banner, the diagram, and the detail of the
 * node that is chosen. Locked down like panelHtml, and no text of a flow is ever put in as markup: the script sets
 * textContent.
 */
function liveHtml({ nonce, cspSource, viewUri, mermaidUri = "", title = "Lispish Flows" }) {
  const csp = contentSecurityPolicy(nonce, cspSource);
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
  #toolbar { display: flex; gap: 0.5rem; align-items: center; margin-bottom: 0.5rem; flex-wrap: wrap; }
  #toolbar select, #toolbar button { background: var(--vscode-button-secondaryBackground); color: var(--vscode-button-secondaryForeground); border: 1px solid var(--vscode-panel-border); padding: 2px 8px; }
  #toolbar button:disabled { opacity: 0.4; cursor: default; }
  #status { color: var(--vscode-descriptionForeground); margin-left: auto; }
  #banner { padding: 4px 8px; margin-bottom: 0.5rem; border-left: 3px solid var(--vscode-editorWarning-foreground); background: var(--vscode-editorWidget-background); }
  #banner.ended { border-color: var(--vscode-charts-green); }
  #banner.failed { border-color: var(--vscode-errorForeground); }
  #notice { color: var(--vscode-errorForeground); min-height: 1.2em; }
  #notice.info { color: var(--vscode-descriptionForeground); }
  #empty { color: var(--vscode-descriptionForeground); }
  #main { display: flex; gap: 1rem; align-items: flex-start; }
  #diagram { flex: 1; overflow: auto; }
  #diagram .node { cursor: pointer; }
  #diagram [data-selected] rect, #diagram [data-selected] polygon, #diagram [data-selected] circle, #diagram [data-selected] path { stroke: var(--vscode-focusBorder) !important; stroke-width: 3px; }
  #diagram .lf-failing rect, #diagram .lf-failing polygon, #diagram .lf-failing circle, #diagram .lf-failing path { stroke: var(--vscode-errorForeground) !important; stroke-width: 3px; }
  #diagram .lf-edge-label { font-size: 12px; fill: var(--vscode-foreground); pointer-events: none; }
  #fallback th, #fallback td { text-align: left; padding: 1px 8px; }
  #diagram .lf-badge { font-size: 11px; fill: var(--vscode-foreground); text-anchor: end; pointer-events: none; }
  #diagram path.lf-sat-low { stroke: #5a9; }
  #diagram path.lf-sat-mid { stroke: #cb3; }
  #diagram path.lf-sat-high { stroke: #e83; stroke-width: 2.5px; }
  #diagram path.lf-sat-full { stroke: #d33; stroke-width: 3px; }
  #diagram path.lf-pulse { stroke-dasharray: 6 4; animation: lf-flow 0.6s linear infinite; }
  @keyframes lf-flow { to { stroke-dashoffset: -10; } }
  @media (prefers-reduced-motion: reduce) { #diagram path.lf-pulse { animation: none; } }
  #detail { width: 18rem; flex: none; border-left: 1px solid var(--vscode-panel-border); padding-left: 1rem; }
  #detail pre { white-space: pre-wrap; word-break: break-word; font-family: var(--vscode-editor-font-family); }
  #tip { position: fixed; pointer-events: none; background: var(--vscode-editorHoverWidget-background); color: var(--vscode-editorHoverWidget-foreground); border: 1px solid var(--vscode-editorHoverWidget-border); padding: 4px 8px; white-space: pre; font-size: 12px; z-index: 10; }
</style>
</head>
<body>
<div id="toolbar" role="toolbar" aria-label="Flow controls">
  <select id="picker" aria-label="Flow"></select>
  <button id="pause" type="button" disabled>Pause</button>
  <button id="resume" type="button" disabled>Resume</button>
  <button id="drain" type="button" disabled>Drain</button>
  <button id="stop" type="button" disabled>Stop</button>
  <span id="status"></span>
</div>
<div id="banner" role="status" hidden></div>
<div id="notice" role="alert"></div>
<p id="empty">No flow is running. Start debugging a Lispish program that starts a flow, or run "Lispish: Attach to flows endpoint".</p>
<div id="main">
  <div id="diagram" role="img" aria-label="Live flow graph"></div>
  <div id="fallback" hidden><table id="fallback-nodes"></table><table id="fallback-edges"></table></div>
  <div id="detail" hidden><h4 id="detail-title"></h4><pre id="detail-body"></pre></div>
</div>
<div id="tip" hidden></div>
<script type="module" nonce="${nonce}" src="${viewUri}"></script>
</body>
</html>`;
}

function escapeHtml(text) {
  return String(text).replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c]);
}

/** The node of a graph (as lispish/flowGraph gives it) that a drawn node stands for, by the data-id of its element (the Mermaid id), or null. */
function nodeForElement(graph, mermaidId) {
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

module.exports = { liveHtml, vendorMedia, MEDIA, makeNonce, panelHtml, nodeForElement, debounce, graphMessage, escapeHtml };
