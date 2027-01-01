// Rich output, drawn. An output that is not text has a media type and a payload, and what draws it is found by the
// media type in a registry, so that more can be added: registerRenderer('image/png', { ... }). Where nothing is
// registered for a type, or drawing fails, the plain text is shown.
//
// A visual is   <pre class="lispish-visual" data-mime="text/vnd.mermaid" [data-plain=".."] [data-update-id=".."]>payload</pre>
// and which hydrate() draws once the page is live. The site writes visuals when it is built (ExampleHtml.cs), with the
// plain text as the content and the payload in data-payload, so that the page reads without JavaScript.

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

const sources = new WeakMap(); // visual to its payload and plain text, read before drawing replaces the content
let drawing = Promise.resolve(); // one at a time, as renderers may share state

// `plain` is what is shown if the visual cannot be drawn.
function sourceOf(element) {
    const written = element.getAttribute('data-payload');
    const content = element.textContent;
    return written === null
        ? { payload: content, plain: element.getAttribute('data-plain') ?? content }
        : { payload: written, plain: content };
}

/** Draws a visual, if there is a renderer for it, and leaves its text as it was if that fails. Settles when it is done. */
export function draw(element, theme = themeOf()) {
    const mediaType = element.getAttribute('data-mime');
    const renderer = renderers.get(mediaType);
    if (!sources.has(element)) sources.set(element, sourceOf(element));
    const { payload, plain } = sources.get(element);
    if (!renderer) {
        element.textContent = plain;
        return Promise.resolve();
    }
    const next = drawing.then(async () => {
        try {
            const node = await renderer.render(payload, { theme });
            element.replaceChildren(node);
            element.setAttribute('data-state', 'drawn');
            if (renderer.label) {
                element.setAttribute('role', 'img');
                // a picture that names itself says more than what kind of thing it is
                element.setAttribute('aria-label', renderer.labelOf?.(node) || renderer.label);
            }
            element.removeAttribute('title');
        } catch (error) {
            element.replaceChildren(plain);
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

// A picture that can be drawn in the dark names the dark colour of each of its own, as "light:dark" pairs.
function darken(node, colours) {
    for (const name of ['fill', 'stroke']) {
        const dark = colours.get(node.getAttribute(name));
        if (dark) node.setAttribute(name, dark);
    }
    for (const child of node.children) darken(child, colours);
}

export function svgRenderer(parse = text => new DOMParser().parseFromString(text, 'image/svg+xml').documentElement) {
    return {
        label: 'Image',
        labelOf: node => node.getAttribute?.('aria-label'),
        render(payload, { theme } = {}) {
            const root = parse(payload);
            if (!root || root.localName?.toLowerCase() !== 'svg' || root.querySelector?.('parsererror'))
                throw new Error('not SVG');
            const colours = theme === 'dark' && root.getAttribute?.('data-lispish-dark');
            if (colours) darken(root, new Map(colours.split(' ').map(pair => pair.split(':'))));
            return document.importNode(sanitise(root), true);
        },
    };
}

/** A picture of the media type, from its data in base64, as an img of a data address. */
export function imageRenderer(mediaType) {
    return {
        label: 'Image',
        render(payload) {
            if (!/^[A-Za-z0-9+/\s]*={0,2}$/.test(payload)) throw new Error('not base64');
            const img = document.createElement('img');
            img.setAttribute('src', `data:${mediaType};base64,${payload.replace(/\s+/g, '')}`);
            img.setAttribute('alt', 'Image');
            img.className = 'lispish-image';
            return img;
        },
    };
}

// HTML, which is drawn without what could run or load anything: scripts, frames, handlers, script addresses, and
// addresses to fetch from elsewhere. A link may go to a page, and is opened without the page that opened it.

const unsafeHtmlElements = new Set([...[...unsafeElements].filter(name => name !== 'a'), 'frame', 'frameset', 'link', 'meta', 'base', 'form', 'applet', 'template', 'noscript']);
const safeLink = /^(https?:|mailto:|#)/i;
// A style is kept only if it is written in the plain way: no escapes, no at-rules, and no function that can fetch or run
// (url, image-set, expression...). The functions that only calculate are the ones that remain once these are taken out.
const calculating = /\b(?:rgba?|hsla?|calc|var|min|max|clamp)\(/gi;
const safeStyle = value => !/[\\@]/.test(value) && !/[(]/.test(value.replace(calculating, '').replace(/[)]/g, ''));
const safePicture = /^(data:image\/(png|jpeg|gif|webp);base64,[A-Za-z0-9+/=]*$|#)/i;

/** Removes from the tree what is not safe to draw as HTML, from the node itself as well as from what is in it. */
export function sanitiseHtml(node) {
    for (const { name, value } of [...node.attributes ?? []]) {
        const lower = name.toLowerCase();
        const text = value.trim();
        const allowed = lower.startsWith('on') ? false
            : lower === 'href' ? safeLink.test(text)
            : lower === 'src' ? safePicture.test(text)
            : ['target', 'srcset', 'action', 'formaction', 'poster', 'ping', 'srcdoc', 'xlink:href', 'background'].includes(lower) ? false
            : lower === 'style' ? safeStyle(value)
            : !unsafeValue.test(value);
        if (!allowed) node.removeAttribute(name);
    }
    if (node.getAttribute?.('href') && node.localName?.toLowerCase() === 'a') node.setAttribute('rel', 'noopener noreferrer');
    for (const child of [...node.children]) {
        if (unsafeHtmlElements.has(child.localName.toLowerCase())) child.remove();
        else sanitiseHtml(child);
    }
    return node;
}

/** HTML in a box of its own. parse gives the body of the page that the text makes, in which nothing runs. */
export function htmlRenderer(parse = text => new DOMParser().parseFromString(text, 'text/html').body) {
    return {
        label: 'Document',
        render(payload) {
            const body = sanitiseHtml(parse(payload));
            const box = document.createElement('div');
            box.className = 'lispish-html';
            // elements and the text between them; a comment is not drawn
            box.append(...[...body.childNodes ?? body.children].filter(node => node.nodeType === undefined || node.nodeType === 1 || node.nodeType === 3));
            return box;
        },
    };
}

/** JSON as a tree of nodes that open. Everything in it is text. */
export function jsonRenderer() {
    const span = (className, text) => Object.assign(document.createElement('span'), { className, textContent: text });
    const build = (value, depth) => {
        if (value === null || typeof value !== 'object') return span(`lispish-json-${value === null ? 'null' : typeof value}`, JSON.stringify(value));
        const entries = Array.isArray(value) ? value.map((v, i) => [i, v]) : Object.entries(value);
        if (!entries.length) return span('lispish-json-empty', Array.isArray(value) ? '[]' : '{}');
        const details = document.createElement('details');
        if (depth < 2) details.setAttribute('open', '');
        details.append(Object.assign(document.createElement('summary'), {
            textContent: Array.isArray(value) ? `Array(${entries.length})` : `Object(${entries.length})`,
        }));
        for (const [key, item] of entries) {
            const row = document.createElement('div');
            row.className = 'lispish-json-entry';
            row.append(span('lispish-json-key', String(key)), span('lispish-json-colon', ': '), build(item, depth + 1));
            details.append(row);
        }
        return details;
    };
    return {
        label: 'Data',
        render(payload) {
            const root = document.createElement('div');
            root.className = 'lispish-json';
            root.append(build(JSON.parse(payload), 0));
            return root;
        },
    };
}

const numberTypes = new Set(['int', 'double', 'decimal']);

// How two cells of a column that are not missing are ordered. Integers past what a number holds exactly arrive as text.
export function compareCells(type, numeric) {
    if (type === 'int') return (a, b) => { const x = BigInt(a), y = BigInt(b); return x < y ? -1 : x > y ? 1 : 0; };
    if (numeric) return (a, b) => Number(a) - Number(b);
    return (a, b) => String(a).localeCompare(String(b));
}

/**
 * A table, from {"columns": [..], "types": [..], "rows": [[..]..], "total": n, "note": ".."}, of which types, total and
 * note can be left out. The note follows the number of rows.
 * A null cell is missing. A click on a heading sorts the rows that are here. Cells are text.
 */
export function tableRenderer() {
    return {
        // no label: a label would make the box an image to a screen reader, and hide the table in it
        render(payload) {
            const { columns = [], types = [], rows = [], total = rows.length, note } = JSON.parse(payload);
            const element = (tag, properties) => Object.assign(document.createElement(tag), properties);
            const numeric = columns.map((_, i) => types[i] ? numberTypes.has(types[i])
                : rows.some(r => typeof r[i] === 'number') && rows.every(r => r[i] == null || typeof r[i] === 'number'));
            const classed = (node, i, missing = false) => {
                const names = [numeric[i] && 'lispish-number', missing && 'lispish-nil'].filter(Boolean).join(' ');
                if (names) node.setAttribute('class', names);
                return node;
            };
            const lines = rows.map(values => {
                const tr = element('tr');
                tr.append(...columns.map((_, i) => classed(element('td', { textContent: String(values[i] ?? 'nil') }), i, values[i] == null)));
                return { values, tr };
            });
            const body = element('tbody');
            body.append(...lines.map(line => line.tr));

            let sorted = null; // { column, direction }, or null for the order given
            const sortBy = (column, headings) => {
                sorted = sorted?.column !== column ? { column, direction: 1 }
                    : sorted.direction === 1 ? { column, direction: -1 } : null;
                const compare = compareCells(types[column], numeric[column]);
                const last = v => v == null || (numeric[column] && types[column] !== 'int' && Number.isNaN(Number(v)));
                const order = !sorted ? lines : [...lines].sort((x, y) => {
                    const a = x.values[column], b = y.values[column];
                    return last(a) || last(b) ? last(a) - last(b) : sorted.direction * compare(a, b);
                });
                body.replaceChildren(...order.map(line => line.tr));
                headings.forEach((th, i) => {
                    if (sorted && i === column) th.setAttribute('aria-sort', sorted.direction === 1 ? 'ascending' : 'descending');
                    else th.removeAttribute('aria-sort');
                });
            };

            const headings = columns.map((name, i) => {
                const th = classed(element('th'), i);
                const button = element('button', { type: 'button' });
                button.append(element('span', { textContent: String(name) }));
                if (types[i]) button.append(element('small', { textContent: types[i] }));
                button.addEventListener('click', () => sortBy(i, headings));
                th.append(button);
                return th;
            });
            const headingRow = element('tr');
            headingRow.append(...headings);
            const head = element('thead');
            head.append(headingRow);

            const table = element('table', { className: 'lispish-table' });
            table.append(head, body);
            const scroll = element('div', { className: 'lispish-table-scroll' });
            scroll.append(table);
            const count = n => n.toLocaleString('en-US');
            const word = total === 1 ? 'row' : 'rows';
            const footer = element('div', {
                className: 'lispish-table-footer',
                textContent: (rows.length < total ? `showing ${count(rows.length)} of ${count(total)} ${word}` : `${count(total)} ${word}`) + (note ? `, ${note}` : ''),
            });
            const box = element('div', { className: 'lispish-table-box' });
            box.append(scroll, footer);
            return box;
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
    registerRenderer('text/html', htmlRenderer());
    registerRenderer('application/json', jsonRenderer());
    for (const type of ['image/png', 'image/jpeg', 'image/gif', 'image/webp']) registerRenderer(type, imageRenderer(type));
}
