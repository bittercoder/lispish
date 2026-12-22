// Rich output, drawn. An output that is not text has a media type and a payload, and what draws it is found by the
// media type in a registry, so that more can be added: registerRenderer('image/png', { ... }). Where nothing is
// registered for a type, or drawing fails, the payload stays as the text it is.
//
// A visual is   <pre class="lispish-visual" data-mime="text/vnd.mermaid" [data-plain=".."] [data-update-id=".."]>payload</pre>
// which the site writes when it is built (ExampleHtml.cs does the same) and which hydrate() draws once the page is live.

/** The renderers, by media type. A renderer is { label, render(payload, { theme }) }, where render gives a node or a promise of one. */
export const renderers = new Map();

export const registerRenderer = (mediaType, renderer) => renderers.set(mediaType, renderer);
export const hasRenderer = mediaType => renderers.has(mediaType);

/** 'dark' or 'light': what the page chose, or else what the system prefers. */
export const themeOf = (root = document.documentElement, systemIsDark = matchMedia('(prefers-color-scheme: dark)').matches) =>
    root.dataset.theme ?? (systemIsDark ? 'dark' : 'light');

/** What to show of the third argument of an output of kind 'rich', or null if it is only text. */
export function richOf(rich, text) {
    const mediaType = rich?.mediaType;
    const payload = rich?.bundle?.[mediaType];
    if (!mediaType || mediaType === 'text/plain' || typeof payload !== 'string') return null;
    return { mediaType, payload, plain: text, updateId: rich.updateId ?? null };
}

/** The element for a visual, which is its payload as text until it is drawn. */
export function visualElement({ mediaType, payload, plain, updateId }, doc = document) {
    const element = doc.createElement('pre');
    element.className = 'lispish-visual';
    element.setAttribute('data-mime', mediaType);
    if (plain !== undefined && plain !== payload) element.setAttribute('data-plain', plain);
    if (updateId) element.setAttribute('data-update-id', updateId);
    element.textContent = payload;
    return element;
}

const sources = new WeakMap(); // visual to its payload, which it is drawn again from
let drawing = Promise.resolve(); // one at a time, as renderers may share state

/** Draws a visual, if there is a renderer for it, and leaves its text as it was if that fails. Settles when it is done. */
export function draw(element, theme = themeOf()) {
    const mediaType = element.getAttribute('data-mime');
    const renderer = renderers.get(mediaType);
    if (!renderer) return Promise.resolve();
    if (!sources.has(element)) sources.set(element, element.textContent);
    const payload = sources.get(element);
    const next = drawing.then(async () => {
        try {
            const node = await renderer.render(payload, { theme });
            element.replaceChildren(node);
            element.setAttribute('data-state', 'drawn');
            if (renderer.label) {
                element.setAttribute('role', 'img');
                element.setAttribute('aria-label', renderer.label);
            }
            element.removeAttribute('title');
        } catch (error) {
            element.replaceChildren(payload);
            element.setAttribute('data-state', 'failed');
            element.removeAttribute('role');
            element.removeAttribute('aria-label');
            element.title = `Could not be drawn: ${error?.message ?? error}`;
        }
    });
    drawing = next;
    return next;
}

/** Draws the visuals in the root, which are not drawn already. Settles when they are. */
export const hydrate = (root = document, theme = themeOf()) => Promise.all(
    [...root.querySelectorAll('.lispish-visual:not([data-state])')].map(element => draw(element, theme)));

/** Draws the visuals in the root again, as the theme has changed, and those that failed in case they now can be. */
export const redraw = (root = document, theme = themeOf()) => Promise.all(
    [...root.querySelectorAll('.lispish-visual[data-state]')].map(element => draw(element, theme)));

/** Shows output of kind 'rich' in the pane. One with the id of one shown before takes its place. Returns the visual, or null if it is only text. */
export function showVisual(pane, rich, text, theme = themeOf()) {
    const shown = richOf(rich, text);
    if (!shown) return null;
    const element = visualElement(shown, pane.ownerDocument);
    replaceOrAppend(pane, element, shown.updateId);
    draw(element, theme);
    return element;
}

/** Shows output of kind 'rich' in the pane: a visual if it has a drawable payload, else the line (from lineOf) of its text. Either takes the place of one of its update id. */
export function showRich(pane, rich, text, lineOf, theme = themeOf()) {
    if (showVisual(pane, rich, text, theme)) return;
    const line = lineOf();
    if (rich?.updateId) line.setAttribute('data-update-id', rich.updateId);
    replaceOrAppend(pane, line, rich?.updateId);
}

/** Puts the node where the one of the same update id is, or at the end. */
export function replaceOrAppend(pane, node, updateId) {
    const earlier = updateId && [...pane.children].find(child => child.getAttribute('data-update-id') === updateId);
    if (earlier) earlier.replaceWith(node);
    else pane.append(node);
}

/** Draws again when the page changes its theme, which theme.js says with an event on the document. */
export function followTheme(root = document) {
    if (following.has(root)) return following.get(root);
    const redrawn = () => redraw(root);
    document.addEventListener('lispish-themechange', redrawn);
    const stop = () => {
        document.removeEventListener('lispish-themechange', redrawn);
        following.delete(root);
    };
    following.set(root, stop);
    return stop;
}
const following = new Map(); // root to what ends it, so that a root is followed once

// SVG, which is drawn without what could run or load anything: scripts, foreign content, handlers, and addresses that
// leave the document. The node is anything with the parts of the DOM that this uses.

const unsafeElements = new Set(['script', 'foreignobject', 'iframe', 'object', 'embed', 'audio', 'video', 'animate', 'animatetransform', 'animatemotion', 'set', 'a', 'use', 'image', 'style']);

// A script address, or a url() that is not of something in the same document.
const unsafeValue = /javascript:|url\s*\(\s*(?!['"]?#)|expression\s*\(/i;

/** Removes from the tree what is not safe to draw, from the node itself as well as from what is in it. */
export function sanitise(node) {
    for (const { name, value } of [...node.attributes]) {
        const lower = name.toLowerCase();
        if (lower.startsWith('on') || /(^|:)href$/.test(lower) || unsafeValue.test(value)) node.removeAttribute(name);
    }
    for (const child of [...node.children]) {
        if (unsafeElements.has(child.localName.toLowerCase())) child.remove();
        else sanitise(child);
    }
    return node;
}

export function svgRenderer(parse = text => new DOMParser().parseFromString(text, 'image/svg+xml').documentElement) {
    return {
        label: 'Image',
        render(payload) {
            const root = parse(payload);
            if (!root || root.localName?.toLowerCase() !== 'svg' || root.querySelector?.('parsererror'))
                throw new Error('not SVG');
            return document.importNode(sanitise(root), true);
        },
    };
}

/** A table, from {"columns": [..], "rows": [[..]..]}. Cells are text. */
export function tableRenderer() {
    return {
        label: 'Table',
        render(payload) {
            const { columns = [], rows = [] } = JSON.parse(payload);
            const cell = (tag, value) => Object.assign(document.createElement(tag), { textContent: String(value ?? '') });
            const row = (tag, values) => {
                const tr = document.createElement('tr');
                tr.append(...values.map(value => cell(tag, value)));
                return tr;
            };
            const table = document.createElement('table');
            table.className = 'lispish-table';
            const head = document.createElement('thead');
            head.append(row('th', columns));
            const body = document.createElement('tbody');
            body.append(...rows.map(values => row('td', values)));
            table.append(head, body);
            return table;
        },
    };
}

// Mermaid is a large file, so it is not loaded until a diagram is to be drawn. It is the build that is vendored with the
// site, as a script that makes window.mermaid, and nothing is fetched from elsewhere.

/** Loads a script once, and settles with what it made. */
export function scriptLoader(url, name, doc = document) {
    let loading;
    return () => loading ??= new Promise((resolve, reject) => {
        const script = doc.createElement('script');
        script.src = url;
        script.charset = 'utf-8'; // what a server that does not say is not to be trusted with
        script.onload = () => globalThis[name] ? resolve(globalThis[name]) : reject(new Error(`${url} did not make ${name}`));
        script.onerror = () => {
            loading = null; // the next one tries again
            reject(new Error(`${url} could not be loaded`));
        };
        doc.head.append(script);
    });
}

/** Draws Mermaid diagrams as SVG, with the theme of the page. load gives the mermaid object. */
export function mermaidRenderer(load) {
    let rendered = 0;
    return {
        label: 'Diagram',
        async render(payload, { theme }) {
            const mermaid = await load();
            // securityLevel strict: the diagram's own text cannot add HTML, scripts or click handlers.
            mermaid.initialize({ startOnLoad: false, securityLevel: 'strict', theme: theme === 'dark' ? 'dark' : 'default' });
            const id = `lispish-mermaid-${++rendered}`;
            let svg;
            try {
                ({ svg } = await mermaid.render(id, payload));
            } catch (error) {
                document.getElementById(`d${id}`)?.remove(); // what Mermaid leaves of a diagram that it could not draw
                throw error;
            }
            const template = document.createElement('template');
            template.innerHTML = svg;
            return template.content.firstElementChild;
        },
    };
}

/** The renderers that come with this: a page that wants others registers them. mermaidUrl is where the vendored Mermaid is. */
export function registerDefaults({ mermaidUrl = new URL('./vendor/mermaid/mermaid.min.js', import.meta.url).href } = {}) {
    registerRenderer('text/vnd.mermaid', mermaidRenderer(scriptLoader(mermaidUrl, 'mermaid')));
    registerRenderer('image/svg+xml', svgRenderer());
    registerRenderer('application/x-lispish-table', tableRenderer());
}
