// Runs inside the flow graph panel. It draws the Mermaid text it is sent with the same renderer as the documentation
// site (lispish-visuals.js), and tells the extension which node is clicked.
import { mermaidRenderer, scriptLoader } from "./lispish-visuals.js";

const vscode = acquireVsCodeApi();
const mermaidUrl = document.querySelector("meta[name=mermaid-url]")?.content ?? new URL("./mermaid.min.js", import.meta.url).href;
const renderer = mermaidRenderer(scriptLoader(mermaidUrl, "mermaid"));
const dark = () => document.body.classList.contains("vscode-dark") || document.body.classList.contains("vscode-high-contrast");

const diagram = document.getElementById("diagram");
let latest = 0;

async function show(message) {
  const mine = ++latest;
  document.getElementById("title").textContent = message.name ? `${message.kind} ${message.name}` : "";
  document.getElementById("empty").hidden = !!message.name;
  const problems = document.getElementById("problems");
  problems.replaceChildren(
    ...message.problems.map((p) => {
      const li = document.createElement("li");
      li.textContent = p.message;
      if (p.severity !== 1) li.className = "warning";
      return li;
    })
  );
  if (!message.mermaid) return diagram.replaceChildren();
  try {
    const svg = await renderer.render(message.mermaid, { theme: dark() ? "dark" : "light" });
    if (mine === latest) diagram.replaceChildren(svg); // a newer graph may have come while this drew
  } catch (error) {
    if (mine === latest) diagram.textContent = `Could not draw the graph: ${error.message ?? error}`;
  }
}

diagram.addEventListener("click", (event) => {
  const mermaidId = event.target.closest?.(".node")?.getAttribute("data-id");
  if (mermaidId) vscode.postMessage({ type: "reveal", mermaidId });
});

window.addEventListener("message", ({ data }) => {
  if (data.type === "graph") show(data);
});
vscode.postMessage({ type: "ready" });
