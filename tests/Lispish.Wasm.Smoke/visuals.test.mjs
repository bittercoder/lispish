// Rich output: the registry of what draws a media type, with a fake document.
import assert from 'node:assert/strict';
import { beforeEach, test } from 'node:test';
import {
    draw, followTheme, hasRenderer, hydrate, mermaidRenderer, redraw, registerRenderer, renderers, replaceOrAppend, richOf, sanitise,
    imageRenderer, jsonRenderer, htmlRenderer, sanitiseHtml, svgRenderer,
    scriptLoader, showVisual, tableRenderer, themeOf, visualElement,
} from '../../src/Lispish.Wasm/wwwroot/lispish-visuals.js';

class Node {
    attributes = [];
    children = [];
    textContent = '';
    constructor(localName = 'pre') { this.localName = localName; this.ownerDocument = fakeDocument; }
    getAttribute(name) { return this.attributes.find(a => a.name === name)?.value ?? null; }
    setAttribute(name, value) { this.removeAttribute(name); this.attributes.push({ name, value: String(value) }); }
    removeAttribute(name) { this.attributes = this.attributes.filter(a => a.name !== name); }
    replaceChildren(...nodes) {
        this.children = nodes.filter(n => n instanceof Node);
        this.textContent = nodes.filter(n => typeof n === 'string').join('');
    }
    append(...nodes) { for (const node of nodes) { this.children.push(node); node.parent = this; } }
    replaceWith(node) { this.parent.children[this.parent.children.indexOf(this)] = node; node.parent = this.parent; }
    remove() { this.parent.children = this.parent.children.filter(c => c !== this); }
    set className(value) { this.setAttribute('class', value); }
    set title(value) { this.setAttribute('title', value); }
    querySelectorAll(selector) {
        const wanted = selector.includes(':not(') ? n => n.getAttribute('data-state') === null
            : n => n.getAttribute('data-state') !== null;
        return this.children.filter(wanted);
    }
    get parentNode() { return this.parent ?? null; }
    get isConnected() { return true; }
}
const fakeDocument = { createElement: tag => new Node(tag), importNode: node => node };
const pane = () => Object.assign(new Node('pre'), { ownerDocument: fakeDocument });

beforeEach(() => renderers.clear());

test('what is drawn is found by the media type, and a text type has nothing to draw', () => {
    registerRenderer('x/y', { render: () => 1 });
    assert.ok(hasRenderer('x/y'));
    assert.ok(!hasRenderer('x/z'));
    assert.equal(richOf({ mediaType: 'text/plain', bundle: { 'text/plain': 'a' } }, 'a', 'light'), null);
    assert.equal(richOf({ mediaType: 'x/y', bundle: {} }, 'a'), null);
    assert.deepEqual(richOf({ mediaType: 'x/y', updateId: 'g', bundle: { 'x/y': 'p' } }, 'a'),
        { mediaType: 'x/y', payload: 'p', plain: 'a', updateId: 'g' });
});

test('a visual is as the site writes it, with the plain text only where it differs', () => {
    const same = visualElement({ mediaType: 'x/y', payload: 'p', plain: 'p', updateId: null }, fakeDocument);
    assert.deepEqual(same.attributes, [{ name: 'class', value: 'lispish-visual' }, { name: 'data-mime', value: 'x/y' }]);
    assert.equal(same.textContent, 'p');
    const other = visualElement({ mediaType: 'x/y', payload: 'p', plain: 'q', updateId: 'g' }, fakeDocument);
    assert.deepEqual(other.attributes.map(a => a.name), ['class', 'data-mime', 'data-plain', 'data-update-id']);
});

test('a visual is drawn from its text, again with another theme, and is its text if drawing fails', async () => {
    const themes = [];
    registerRenderer('x/y', { label: 'Thing', render: (payload, { theme }) => { themes.push(theme); return Object.assign(new Node('svg'), { id: payload }); } });
    const element = visualElement({ mediaType: 'x/y', payload: 'p', plain: 'p' }, fakeDocument);
    await draw(element, 'light');
    assert.equal(element.getAttribute('data-state'), 'drawn');
    assert.equal(element.children[0].id, 'p');
    assert.equal(element.getAttribute('aria-label'), 'Thing');
    await draw(element, 'dark');
    assert.deepEqual(themes, ['light', 'dark']);
    assert.equal(element.children[0].id, 'p'); // from the payload, not from the picture

    registerRenderer('x/bad', { render: () => { throw new Error('nope'); } });
    const bad = visualElement({ mediaType: 'x/bad', payload: 'src', plain: 'src' }, fakeDocument);
    await draw(bad, 'light');
    assert.equal(bad.getAttribute('data-state'), 'failed');
    assert.equal(bad.textContent, 'src');
    assert.match(bad.getAttribute('title'), /nope/);
});

test('a visual that cannot be drawn shows the plain text, and is drawn from its payload once it can be', async () => {
    registerRenderer('x/bad', { render: () => { throw new Error('nope'); } });
    const bad = visualElement({ mediaType: 'x/bad', payload: 'src', plain: 'plain' }, fakeDocument);
    await draw(bad, 'light');
    assert.equal(bad.textContent, 'plain');

    const unknown = visualElement({ mediaType: 'x/late', payload: 'src', plain: 'plain' }, fakeDocument);
    await draw(unknown, 'light');
    assert.equal(unknown.textContent, 'plain');

    const seen = [];
    registerRenderer('x/bad', { render: payload => { seen.push(payload); return new Node('svg'); } });
    registerRenderer('x/late', { render: payload => { seen.push(payload); return new Node('svg'); } });
    await draw(bad, 'light');
    await draw(unknown, 'light');
    assert.deepEqual(seen, ['src', 'src']);
});

test('a visual the site wrote is drawn from its payload attribute, and shows its text if that fails', async () => {
    const written = mime => {
        const element = Object.assign(new Node(), { textContent: 'a table' });
        element.setAttribute('data-mime', mime);
        element.setAttribute('data-payload', '{"rows":[]}');
        return element;
    };
    const seen = [];
    registerRenderer('x/y', { render: payload => { seen.push(payload); return new Node('svg'); } });
    registerRenderer('x/bad', { render: () => { throw new Error('nope'); } });
    const good = written('x/y');
    await draw(good, 'light');
    await draw(good, 'dark');
    assert.deepEqual(seen, ['{"rows":[]}', '{"rows":[]}']);

    for (const mime of ['x/bad', 'x/none']) {
        const element = written(mime);
        await draw(element, 'light');
        assert.equal(element.textContent, 'a table');
    }
});

test('hydrate draws those that are not drawn, and redraw those that are', async () => {
    const seen = [];
    registerRenderer('x/y', { render: (p, { theme }) => { seen.push(`${p}:${theme}`); return new Node('svg'); } });
    const root = pane();
    root.append(visualElement({ mediaType: 'x/y', payload: 'a', plain: 'a' }, fakeDocument));
    await hydrate(root, 'light');
    await hydrate(root, 'light'); // already drawn
    await redraw(root, 'dark');
    assert.deepEqual(seen, ['a:light', 'a:dark']);
});

test('output with the id of one shown before takes its place', () => {
    registerRenderer('x/y', { render: () => new Node('svg') });
    const output = pane();
    const rich = (payload, updateId) => ({ mediaType: 'x/y', updateId, bundle: { 'x/y': payload } });
    showVisual(output, rich('one', 'g'), 'one', 'light');
    showVisual(output, rich('other', 'h'), 'other', 'light');
    showVisual(output, rich('two', 'g'), 'two', 'light');
    assert.equal(output.children.length, 2);
    assert.equal(output.children[0].getAttribute('data-update-id'), 'g');
    assert.equal(output.children[1].getAttribute('data-update-id'), 'h');
    const text = new Node('span');
    replaceOrAppend(output, text, null);
    assert.equal(output.children.length, 3);
});

test('text that is not rich is not a visual', () => {
    assert.equal(showVisual(pane(), { mediaType: 'text/plain', bundle: { 'text/plain': 'a' } }, 'a', 'light'), null);
});

test('the theme is the one chosen, or else the system', () => {
    assert.equal(themeOf({ dataset: {} }, true), 'dark');
    assert.equal(themeOf({ dataset: {} }, false), 'light');
    assert.equal(themeOf({ dataset: { theme: 'light' } }, true), 'light');
});

test('mermaid is drawn strictly, with the theme, from what is loaded once drawing is asked for', async () => {
    const calls = [];
    const mermaid = {
        initialize: options => calls.push(options),
        render: async (id, text) => ({ svg: `<svg>${text}</svg>` }),
    };
    const svg = Object.assign(new Node('svg'), { id: 'made' });
    globalThis.document = { createElement: () => ({ set innerHTML(v) { this.html = v; }, content: { get firstElementChild() { return Object.assign(svg, { from: this.html }); } } }) };
    let loads = 0;
    const renderer = mermaidRenderer(async () => { loads++; return mermaid; });
    assert.equal(loads, 0);
    await renderer.render('graph TD; A-->B', { theme: 'dark' });
    await renderer.render('graph TD; A-->B', { theme: 'light' });
    assert.deepEqual(calls.map(c => [c.securityLevel, c.theme, c.startOnLoad]), [['strict', 'dark', false], ['strict', 'default', false]]);
    delete globalThis.document;
});

test('SVG is drawn without scripts, foreign content, handlers or addresses that leave it', () => {
    const el = (localName, attrs = {}, ...children) => {
        const node = new Node(localName);
        for (const [k, v] of Object.entries(attrs)) node.setAttribute(k, v);
        children.forEach(c => node.append(c));
        return node;
    };
    const root = el('svg', { viewBox: '0 0 1 1' },
        el('script'), el('foreignObject'), el('use', { href: '#a' }),
        el('g', { onclick: 'x()', fill: 'url(http://evil/x)' },
            el('rect', { fill: 'url(#grad)', 'xlink:href': 'http://evil', style: 'fill:javascript:1' }),
            el('path', { d: 'M0 0 L1 1' })));
    sanitise(root);
    root.setAttribute('style', 'background:url(http://evil/x)');
    root.setAttribute('onload', 'x()');
    sanitise(root);
    assert.deepEqual(root.attributes, [{ name: 'viewBox', value: '0 0 1 1' }]);
    assert.deepEqual(root.children.map(c => c.localName), ['g']);
    const [g] = root.children;
    assert.deepEqual(g.attributes, []);
    assert.deepEqual(g.children[0].attributes, [{ name: 'fill', value: 'url(#grad)' }]);
    assert.deepEqual(g.children[1].attributes, [{ name: 'd', value: 'M0 0 L1 1' }]);
});

test('a visual that failed is tried again when the theme changes, and Mermaid\'s leftovers are removed', async () => {
    let fails = true;
    registerRenderer('x/y', { render: () => { if (fails) throw new Error('no'); return new Node('svg'); } });
    const root = pane();
    const element = visualElement({ mediaType: 'x/y', payload: 'a', plain: 'a' }, fakeDocument);
    root.append(element);
    await hydrate(root, 'light');
    assert.equal(element.getAttribute('data-state'), 'failed');
    fails = false;
    await redraw(root, 'dark');
    assert.equal(element.getAttribute('data-state'), 'drawn');

    const removed = [];
    globalThis.document = { getElementById: id => ({ remove: () => removed.push(id) }) };
    const failing = mermaidRenderer(async () => ({ initialize() {}, render: async () => { throw new Error('syntax'); } }));
    await assert.rejects(failing.render('x', { theme: 'light' }), /syntax/);
    assert.deepEqual(removed, ['dlispish-mermaid-1']);
    delete globalThis.document;
});

test('a theme is followed once for a root', () => {
    const listeners = [];
    globalThis.document = { addEventListener: (_, f) => listeners.push(f), removeEventListener: () => {} };
    const root = {};
    const stop = followTheme(root);
    assert.equal(followTheme(root), stop);
    assert.equal(listeners.length, 1);
    stop();
    delete globalThis.document;
});

const tableOf = payload => {
    globalThis.document = { createElement: tag => Object.assign(new Node(tag), { listeners: {}, addEventListener(type, f) { this.listeners[type] = f; } }) };
    const box = tableRenderer().render(JSON.stringify(payload));
    delete globalThis.document;
    const [scroll, footer] = box.children;
    const [table] = scroll.children;
    const [head, body] = table.children;
    const headings = head.children[0].children;
    return {
        box, footer, headings,
        names: () => headings.map(th => th.children[0].children[0].textContent),
        types: () => headings.map(th => th.children[0].children[1]?.textContent),
        cells: column => body.children.map(tr => tr.children[column].textContent),
        row: i => body.children[i].children,
        click: column => {
            globalThis.document = { createElement: tag => new Node(tag) };
            headings[column].children[0].listeners.click();
            delete globalThis.document;
        },
    };
};
const people = { columns: ['name', 'age'], types: ['string', 'int'], rows: [['bob', 9], ['ann', 41], ['cat', null], ['dan', 10]], total: 4 };

test('a table is of text, and not of what the text says', () => {
    const table = tableOf({ columns: ['a'], rows: [['<b>x</b>'], [2]] });
    assert.deepEqual(table.names(), ['a']);
    assert.deepEqual(table.cells(0), ['<b>x</b>', '2']);
});

test('a table shows the types under the names, numbers on the right and nil where a cell is missing', () => {
    const table = tableOf(people);
    assert.deepEqual(table.names(), ['name', 'age']);
    assert.deepEqual(table.types(), ['string', 'int']);
    assert.equal(table.headings[0].getAttribute('class'), null);
    assert.equal(table.headings[1].getAttribute('class'), 'lispish-number');
    assert.equal(table.row(0)[1].getAttribute('class'), 'lispish-number');
    assert.equal(table.row(2)[1].textContent, 'nil');
    assert.equal(table.row(2)[1].getAttribute('class'), 'lispish-number lispish-nil');
    assert.equal(table.footer.textContent, '4 rows');
});

test('a table without types takes the columns of numbers for numbers', () => {
    const table = tableOf({ columns: ['a', 'b'], rows: [[1, 'x'], [null, 2]] });
    assert.equal(table.headings[0].getAttribute('class'), 'lispish-number');
    assert.equal(table.headings[1].getAttribute('class'), null);
});

test('a table of only some of the rows says how many there are', () => {
    assert.equal(tableOf({ columns: ['a'], rows: [[1]], total: 12000 }).footer.textContent, 'showing 1 of 12,000 rows');
    assert.equal(tableOf({ columns: ['a'], rows: [[1]], total: 1 }).footer.textContent, '1 row');
});

test('a click on a heading sorts by it, then the other way, then not at all, with missing cells last', () => {
    const table = tableOf(people);
    table.click(1);
    assert.deepEqual(table.cells(1), ['9', '10', '41', 'nil']);
    assert.equal(table.headings[1].getAttribute('aria-sort'), 'ascending');
    table.click(1);
    assert.deepEqual(table.cells(1), ['41', '10', '9', 'nil']);
    assert.equal(table.headings[1].getAttribute('aria-sort'), 'descending');
    table.click(1);
    assert.deepEqual(table.cells(0), ['bob', 'ann', 'cat', 'dan']);
    assert.equal(table.headings[1].getAttribute('aria-sort'), null);
    table.click(0);
    assert.deepEqual(table.cells(0), ['ann', 'bob', 'cat', 'dan']);
    table.click(1);
    assert.equal(table.headings[0].getAttribute('aria-sort'), null);
});

test('numbers that are written as text are sorted as numbers', () => {
    const table = tableOf({ columns: ['n', 'd'], types: ['int', 'decimal'], rows: [['9007199254740993', '10.50'], ['9007199254740992', '9.00'], [2, '##NaN']] });
    table.click(0);
    assert.deepEqual(table.cells(0), ['2', '9007199254740992', '9007199254740993']);
    table.click(1);
    assert.deepEqual(table.cells(1), ['9.00', '10.50', '##NaN']);
});

test('a script is loaded once, and again after it failed', async () => {
    const scripts = [];
    const doc = { createElement: () => { const s = {}; scripts.push(s); return s; }, head: { append() {} } };
    globalThis.thing = { ok: true };
    const load = scriptLoader('./a.js', 'thing', doc);
    const first = load();
    assert.equal(load(), first);
    scripts[0].onload();
    assert.deepEqual(await first, { ok: true });
    delete globalThis.thing;

    const failing = scriptLoader('./b.js', 'nothing', doc);
    const attempt = failing();
    scripts[1].onerror();
    await assert.rejects(attempt, /could not be loaded/);
    failing();
    assert.equal(scripts.length, 3);
});

const el = (localName, attrs = {}, ...children) => {
    const node = new Node(localName);
    for (const [k, v] of Object.entries(attrs)) node.setAttribute(k, v);
    children.forEach(c => node.append(c));
    return node;
};

test('a picture is an img of a data address, and only of base64', () => {
    globalThis.document = fakeDocument;
    const img = imageRenderer('image/png').render('iVBORw0KGgo=');
    assert.equal(img.localName, 'img');
    assert.equal(img.getAttribute('src'), 'data:image/png;base64,iVBORw0KGgo=');
    assert.throws(() => imageRenderer('image/png').render('a" onerror="x()'), /base64/);
    delete globalThis.document;
});

test('html is drawn without scripts, frames, handlers, script addresses or anything fetched from elsewhere', () => {
    const body = el('body', {},
        el('script'), el('iframe', { src: 'http://evil' }), el('style'), el('link', { href: 'x' }), el('form', { action: 'http://evil' }),
        el('p', { onclick: 'x()', style: 'color:red', class: 'k' },
            el('a', { href: 'javascript:alert(1)' }),
            el('a', { href: 'https://ok.example/x', target: '_blank' }),
            el('a', { href: '#top' }),
            el('img', { src: 'http://evil/x.png' }),
            el('img', { src: 'data:image/png;base64,AAAA' }),
            el('b', { style: 'background:url(http://evil/x)' })));
    sanitiseHtml(body);
    assert.deepEqual(body.children.map(c => c.localName), ['p']);
    const [p] = body.children;
    assert.deepEqual(p.attributes, [{ name: 'style', value: 'color:red' }, { name: 'class', value: 'k' }]);
    const [bad, good, local, remote, inline, styled] = p.children;
    assert.equal(bad.getAttribute('href'), null);
    assert.equal(good.getAttribute('href'), 'https://ok.example/x');
    assert.equal(good.getAttribute('rel'), 'noopener noreferrer');
    assert.equal(good.getAttribute('target'), null);
    assert.equal(local.getAttribute('href'), '#top');
    assert.equal(remote.getAttribute('src'), null);
    assert.equal(inline.getAttribute('src'), 'data:image/png;base64,AAAA');
    assert.equal(styled.getAttribute('style'), null);
});

test('html is put in a box of its own, drawn from what the page parses', () => {
    globalThis.document = fakeDocument;
    const parsed = el('body', {}, el('script'), el('b'));
    const box = htmlRenderer(() => parsed).render('<b></b>');
    assert.equal(box.getAttribute('class'), 'lispish-html');
    assert.deepEqual(box.children.map(c => c.localName), ['b']);
    delete globalThis.document;
});

test('json is a tree that opens, of text and not of what the text says', () => {
    globalThis.document = fakeDocument;
    const tree = jsonRenderer().render('{"a":[1,"<b>"],"n":null}');
    const text = n => n.textContent + n.children.map(text).join('');
    assert.equal(tree.getAttribute('class'), 'lispish-json');
    assert.match(text(tree), /a.*1.*<b>.*n.*null/s);
    assert.ok(!tree.children.some(c => c.localName === 'b'));
    assert.throws(() => jsonRenderer().render('{'), Error);
    delete globalThis.document;
});

test('html keeps the text that is not in an element, and drops comments', () => {
    globalThis.document = fakeDocument;
    const text = { nodeType: 3, data: 'Hello ' };
    const comment = { nodeType: 8, data: 'x' };
    const bold = el('b');
    const body = Object.assign(el('body'), { childNodes: [text, bold, comment] });
    body.children = [bold];
    const box = htmlRenderer(() => body).render('Hello <b></b>');
    assert.deepEqual(box.children, [text, bold]);
    delete globalThis.document;
});

test('html cannot fetch through the background attribute or a style that is written to hide a url', () => {
    const hostile = [
        { background: 'http://evil/x.png' },
        { style: 'background:u\\72l(http://evil/p)' },
        { style: 'background:image-set("http://evil/p" 1x)' },
        { style: '@import "http://evil"' },
        { style: 'width:expression(alert(1))' },
    ];
    for (const attrs of hostile) {
        const td = el('td', attrs);
        sanitiseHtml(el('table', {}, td));
        assert.deepEqual(td.attributes, [], JSON.stringify(attrs));
    }
    const kept = el('p', { style: 'color:rgb(1, 2, 3); margin:calc(1px + 2px)' });
    sanitiseHtml(el('div', {}, kept));
    assert.equal(kept.getAttribute('style'), 'color:rgb(1, 2, 3); margin:calc(1px + 2px)');
});

test('a chart takes its dark colours in the dark theme, and is named by its own label', () => {
    const chart = () => el('svg', { 'data-lispish-dark': '#ffffff:#191919 #191919:#efefef #257de0:#338ced', 'aria-label': 'bar chart' },
        el('rect', { fill: '#ffffff' }),
        el('g', {}, el('text', { fill: '#191919' }), el('path', { stroke: '#257de0', fill: 'none' })));
    const fills = root => [root.children[0].getAttribute('fill'), ...root.children[1].children.map(c => c.getAttribute('fill') ?? '')];
    globalThis.document = fakeDocument;

    const renderer = svgRenderer(chart);
    const light = renderer.render('<svg/>', { theme: 'light' });
    assert.deepEqual(fills(light), ['#ffffff', '#191919', 'none']);

    const dark = renderer.render('<svg/>', { theme: 'dark' });
    assert.deepEqual(fills(dark), ['#191919', '#efefef', 'none']);
    assert.equal(dark.children[1].children[1].getAttribute('stroke'), '#338ced');
    assert.equal(renderer.labelOf(dark), 'bar chart');
});
