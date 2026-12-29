// The debugger's Variables and Watch panels, which show values as trees that open, and the popup that shows one value
// with room to spare.
import { button } from './lispish-editor.js';
import { closeOnBackdrop, colouredNodes, create, createSvg } from './dom.js';
import { compareCells } from './lispish-visuals.js';
import { coloured, expandable, expressionFor, paint, pretty, rows, size, sources, table } from './playground-values.js';

const icons = {
    open: 'M15 3h6v6M21 3l-7 7M9 21H3v-6M3 21l7-7',
    watch: 'M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12zM12 9a3 3 0 1 0 0 6 3 3 0 1 0 0-6z',
    remove: 'M6 6l12 12M18 6L6 18',
};

function icon(name) {
    const drawn = createSvg('svg', { viewBox: '0 0 24 24', 'aria-hidden': 'true' });
    drawn.append(createSvg('path', { d: icons[name] }));
    return drawn;
}

// Room enough for the longest tooltip beside its button.
const tipWidth = 180;

function action(name, label, tip, run) {
    const element = button('', { class: 'lispish-action', 'aria-label': label }, run);
    element.append(icon(name), create('span', { class: 'lispish-tip', 'aria-hidden': 'true' }, tip));
    const place = () => element.classList.toggle('lispish-tip-above',
        element.parentElement.getBoundingClientRect().right + tipWidth > document.documentElement.clientWidth);
    element.addEventListener('pointerenter', place);
    element.addEventListener('focus', place);
    return element;
}

const mostRemembered = 5000;

// Colours parts of text into an element, through the runtime's highlighter. It answers later, so they are shown plain
// until it has, and what it said is remembered, as the rows are replaced at every step.
function createPainter(highlight) {
    const known = new Map();
    const asked = new Map(); // the requests not yet answered, so that a text is asked about once
    const spansOf = text => known.get(text) ?? [];

    function ask(text) {
        if (!asked.has(text)) {
            asked.set(text, highlight(text).then(spans => {
                if (known.size >= mostRemembered) known.clear();
                known.set(text, spans);
            }).finally(() => asked.delete(text)));
        }

        return asked.get(text);
    }

    return (element, parts) => {
        const show = () => element.replaceChildren(...colouredNodes(coloured(parts, spansOf)));
        show();
        const unknown = sources(parts).filter(text => !known.has(text));
        // By the time it answers, the row may have been replaced by that of another step.
        if (unknown.length) Promise.all(unknown.map(ask)).then(() => element.isConnected && show(), () => { });
        return element;
    };
}

// Replacing the rows of a panel would otherwise drop the focus from the button that was pressed.
function replaceKeepingFocus(element, children) {
    const focused = element.contains(document.activeElement) ? document.activeElement.dataset.focus : undefined;
    element.replaceChildren(...children);
    if (focused !== undefined) element.querySelector(`[data-focus="${CSS.escape(focused)}"]`)?.focus();
}

const noAction = () => create('span', { class: 'lispish-action' });

function panel(cls, { paintInto, onOpen, onWatch, onRemove }) {
    const element = create('div', { class: `lispish-values ${cls}` });
    const open = new Set();
    const shown = new Map();
    let last; // what was shown, to be shown again as rows open and close

    function render() {
        const { trees, values, before, none } = last;
        const lines = rows(trees, values, before, { open, shown }).map(line);
        replaceKeepingFocus(element, lines.length || !none ? lines : [create('p', { class: 'lispish-quiet' }, none)]);
    }

    function line(row) {
        const indented = create('div', { class: 'lispish-row', style: `--depth: ${row.depth}` });
        if (row.note) {
            indented.append(create('span', { class: 'lispish-quiet lispish-note' }, row.note));
            return indented;
        }

        if (row.more) {
            indented.append(button(row.more.words, { class: 'lispish-more', 'data-focus': `more ${row.more.id}` }, () => {
                shown.set(row.more.id, row.more.count);
                render();
            }));
            return indented;
        }

        const toggle = row.expandable
            ? button('', { class: 'lispish-toggle', 'aria-expanded': String(row.open), 'data-focus': row.id }, () => {
                if (!open.delete(row.id)) open.add(row.id);
                render();
            })
            : create('div', { class: 'lispish-toggle' });
        toggle.append(
            create('span', { class: 'lispish-chevron', 'aria-hidden': 'true' }, row.expandable ? row.open ? '▾' : '▸' : ''),
            create('span', { class: 'lispish-key' }, row.key),
            ...row.open ? [] : [paintInto(create('span', { class: 'lispish-shown' }), row.painted)],
            create('small', { class: 'lispish-size' }, row.size));

        const what = row.expression ?? row.key;
        const opener = row.expandable
            ? action('open', `Open ${what} in inspector`, 'Open in inspector',
                () => onOpen(last.values[row.root], row.path))
            : noAction();
        let second = noAction();
        if (onRemove && row.depth === 0)
            second = action('remove', `Stop watching ${row.key}`, 'Stop watching', () => onRemove(row.root));
        else if (row.expression !== null)
            second = action('watch', `Watch ${what}`, 'Watch this variable', () => onWatch(row.expression));
        indented.append(toggle, create('span', { class: 'lispish-actions' }, opener, second));
        if (row.changed) indented.classList.add('lispish-changed');
        if (row.failed) indented.classList.add('lispish-unknown');
        return indented;
    }

    return {
        element,
        show(trees, values, before, none) {
            last = { trees, values, before, none };
            render();
        },
        forget() {
            open.clear();
            shown.clear();
        },
    };
}

function createPopup(paintInto) {
    const crumbs = create('nav', { 'aria-label': 'Where this value is' });
    const heading = create('span', { class: 'lispish-quiet' });
    const body = create('div', { class: 'lispish-inspector-body' });
    const foot = create('p', { class: 'lispish-inspector-path' });
    let tab = 'table';
    let sort = null;
    let shown; // the trees, the value opened and where in it the popup is

    const tabs = Object.entries({ table: 'Table', pretty: 'Pretty print' }).map(([id, words]) =>
        button(words, { 'data-tab': id }, () => {
            tab = id;
            render();
        }));
    const element = create('dialog', { class: 'lispish-dialog lispish-inspector', 'aria-label': 'Value inspector' },
        create('div', { class: 'lispish-inspector-head' }, crumbs, heading, create('span', { class: 'lispish-grow' }),
            ...tabs, button('Close', {}, () => element.close())),
        body, foot);
    closeOnBackdrop(element);

    function go(path) {
        shown.path = path;
        sort = null;
        render();
    }

    function cell(found) {
        if (!found) return create('td', {});
        const { trees, path } = shown;
        const value = paintInto(create('span', { class: 'lispish-shown' }), paint(trees, found.tree, 60));
        if (!expandable(trees[found.tree])) return create('td', {}, value);
        const into = button('', { class: 'lispish-into' }, () => go([...path, ...found.path]));
        into.append(value);
        return create('td', {}, into);
    }

    function tableOf(id) {
        const { trees } = shown;
        const { columns, rows: unsorted } = table(trees, id);
        const written = (row, column) => column ? trees[row.cells[column - 1]?.tree]?.text ?? '' : row.key;
        const texts = sort ? unsorted.map(row => written(row, sort.column)) : [];
        const compare = compareCells('', texts.every(text => text !== '' && !Number.isNaN(Number(text))));
        const sorted = sort
            ? [...unsorted].sort((a, b) => compare(written(a, sort.column), written(b, sort.column)) * sort.direction)
            : unsorted;
        const head = columns.map((name, column) => {
            const by = button(name, {}, () => {
                sort = { column, direction: sort?.column === column ? -sort.direction : 1 };
                render();
            });
            const direction = sort?.column === column ? sort.direction > 0 ? 'ascending' : 'descending' : 'none';
            return create('th', { scope: 'col', 'aria-sort': direction }, by);
        });
        return create('table', {},
            create('thead', {}, create('tr', {}, ...head)),
            create('tbody', {}, ...sorted.map(row => create('tr', {},
                create('td', {}, row.key), ...row.cells.map(cell)))));
    }

    function render() {
        const { trees, name, value, path } = shown;
        let id = value;
        let expression = name;
        const trail = [button(name, {}, () => go([]))];
        for (const [depth, index] of path.entries()) {
            const part = trees[id].parts[index];
            id = part.tree;
            expression = expressionFor(expression, part);
            trail.push(create('span', { 'aria-hidden': 'true' }, '›'), button(part.key, {}, () => go(path.slice(0, depth + 1))));
        }

        const tree = trees[id];
        crumbs.replaceChildren(...trail);
        heading.textContent = [tree.name ?? tree.kind, size(tree)].filter(Boolean).join(' · ');
        for (const each of tabs) each.setAttribute('aria-pressed', String(each.dataset.tab === tab));
        body.replaceChildren(tab === 'table' ? tableOf(id) : paintInto(create('pre', {}), pretty(trees, id)));
        foot.textContent = expression ?? 'This part has no expression that gets it.';
    }

    return {
        element,
        open(trees, name, value, path) {
            shown = { trees, name, value, path };
            sort = null;
            render();
            element.showModal();
        },
        // What is shown is let go of, so that a closed debugger does not keep its recording.
        close() {
            element.close();
            shown = undefined;
        },
    };
}

/** onAddWatch is given an expression to watch, and onRemoveWatch the place of the watch to take away. */
export function createInspector({ highlight, onAddWatch, onRemoveWatch }) {
    const paintInto = createPainter(highlight);
    const popup = createPopup(paintInto);
    let current = null; // the recording and the step shown

    const watch = expression => {
        if (!current.step.watches.some(each => each.name === expression)) onAddWatch(expression);
    };
    const openIn = (value, path) => popup.open(current.recording.trees, value.name, value.tree, path);
    const variables = panel('lispish-variables', { paintInto, onOpen: openIn, onWatch: watch });
    const watched = panel('lispish-watched', { paintInto, onOpen: openIn, onWatch: watch, onRemove: onRemoveWatch });

    function render() {
        const { recording, step, before } = current;
        variables.show(recording.trees, step.variables, before?.variables ?? null, 'None yet.');
        watched.show(recording.trees, step.watches, before?.watches ?? null);
    }

    return {
        variables: variables.element,
        watched: watched.element,
        popup: popup.element,
        show(recording, at) {
            current = { recording, step: recording.steps[at], before: recording.steps[at - 1] ?? null };
            render();
        },
        close() {
            popup.close();
            current = null;
        },
        forget() {
            variables.forget();
            watched.forget();
        },
    };
}
