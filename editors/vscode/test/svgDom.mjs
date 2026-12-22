// A small DOM for the SVG that Mermaid draws (well-formed XML, no scripts): elements with what the patcher touches, and a
// loader for the fixtures in test/fixtures, which are real Mermaid output (see scripts/render-fixtures.mjs).
import fs from "node:fs";
import path from "node:path";

const unescape = (s) => s.replace(/&quot;/g, '"').replace(/&gt;/g, ">").replace(/&lt;/g, "<").replace(/&#39;/g, "'").replace(/&amp;/g, "&");

export class El {
  constructor(tag, attrs = {}) { this.tagName = tag; this.attrs = { ...attrs }; this.children = []; this.parent = null; this._text = ""; this.writes = 0; }
  getAttribute(n) { return this.attrs[n] ?? null; }
  setAttribute(n, v) { this.attrs[n] = String(v); this.writes++; }
  removeAttribute(n) { delete this.attrs[n]; this.writes++; }
  get ownerDocument() { return this.root?.doc ?? this.parent?.ownerDocument; }
  get textContent() { return this._text + this.children.map((c) => c.textContent).join(""); }
  set textContent(v) { this.children = []; this._text = String(v); this.writes++; }
  append(c) { this.children.push(c); c.parent = this; }
  descendants() { return this.children.flatMap((c) => [c, ...c.descendants()]); }
  querySelectorAll(sel) {
    const m = /^\[([\w-]+)\]$/.exec(sel) ?? /^(\w+)$/.exec(sel);
    if (!m) throw new Error(`the fake DOM does not know the selector ${sel}`);
    return this.descendants().filter((e) => (sel.startsWith("[") ? e.attrs[m[1]] !== undefined : e.tagName === m[1]));
  }
  querySelector(sel) { return this.querySelectorAll(sel)[0] ?? null; }
}

/** Parses an svg string to El elements; the document gives createElementNS. */
export function parseSvg(text) {
  const doc = { createElementNS: (_, tag) => new El(tag) };
  const root = new El("#root");
  root.doc = doc;
  const stack = [root];
  for (const m of text.matchAll(/<(\/?)([\w:-]+)((?:\s+[\w:-]+="[^"]*")*)\s*(\/?)>|([^<]+)/g)) {
    const top = stack[stack.length - 1];
    if (m[5] !== undefined) { top._text += unescape(m[5]); continue; }
    if (m[1]) { stack.pop(); continue; }
    const el = new El(m[2], Object.fromEntries([...m[3].matchAll(/([\w:-]+)="([^"]*)"/g)].map((a) => [a[1], unescape(a[2])])));
    top.append(el);
    if (!m[4]) stack.push(el);
  }
  const svg = root.children[0];
  svg.root = root;
  return svg;
}

const fixtures = path.join(import.meta.dirname, "fixtures");
/** The fixtures: { name, mermaid, mermaidIds, mermaidVersion, svg }. */
export const loadFixtures = () => fs.readdirSync(fixtures).filter((f) => f.endsWith(".json")).sort().map((f) => JSON.parse(fs.readFileSync(path.join(fixtures, f), "utf8")));
export const loadFixture = (name) => loadFixtures().find((f) => f.name === name);
