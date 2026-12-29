// What the debugger's panels show of the trees of a recording, worked out without a page. A part of the text is a pair
// of it and a mark: 'opaque' for a value that is not code, 'cut' for code that stops short, 'plain' for words that are
// left as they are, or null.
import { segments } from './highlight.js';

const brackets = { list: ['(', ')'], vector: ['[', ']'], map: ['{', '}'], set: ['#{', '}'] };
const keyed = new Set(['map', 'record', 'object']);

const bracketsOf = tree => tree.kind === 'record' ? [`#<${tree.name} `, '>'] : brackets[tree.kind];
// What a list written in shorthand is made of would not be written as it is.
const openedUp = tree => tree.parts && !tree.shorthand && bracketsOf(tree);
const markOf = written => written.startsWith('#<') ? 'opaque' : written.endsWith('…') ? 'cut' : null;
const length = parts => parts.reduce((total, [text]) => total + text.length, 0);
const keyOf = (tree, part) => keyed.has(tree.kind) ? [[part.key, markOf(part.key)], [' ', null]] : [];
const joined = parts => parts.map(([part]) => part).join('');

/** The text for the runtime to colour: the whole with what is marked hidden, and then each cut part by itself. */
export function sources(parts) {
    const whole = parts.map(([part, mark]) => mark ? 'x'.repeat(part.length) : part).join('');
    return [whole, ...parts.filter(([, mark]) => mark === 'cut').map(([part]) => part)];
}

/**
 * The parts as pairs of a part and the name of its colour, or null, as colouredNodes takes them. spansOf gives the
 * runtime's spans for one of the texts that sources names.
 */
export function coloured(parts, spansOf) {
    const [whole] = sources(parts);
    const marked = [];
    const own = [];
    let start = 0;
    for (const [part, mark] of parts) {
        const end = start + part.length;
        if (mark) marked.push({ start, end });
        if (mark === 'opaque') own.push({ start, length: part.length, class: mark });
        if (mark === 'cut') own.push(...spansOf(part).map(span => ({ ...span, start: start + span.start })));
        start = end;
    }

    const clear = span => marked.every(mark => span.start + span.length <= mark.start || span.start >= mark.end);
    return segments(joined(parts), [...spansOf(whole).filter(clear), ...own].sort((a, b) => a.start - b.start));
}

/** The expression for a part, given that of what it is in, or null where no program can get at it. */
export const expressionFor = (expression, part) =>
    expression !== null && part.before != null ? part.before + expression + part.after : null;

/** A value on one line, stopping once it is longer than will be seen. */
export function paint(trees, id, most = 200) {
    const tree = trees[id];
    const around = openedUp(tree);
    if (!around) return [[tree.text, markOf(tree.text)]];

    const painted = [[around[0], null]];
    let used = around[0].length;
    for (const [i, part] of tree.parts.entries()) {
        const room = most - used;
        if (room <= 0) return [...painted, ['…', null]];
        const next = [...i ? [[' ', null]] : [], ...keyOf(tree, part), ...paint(trees, part.tree, room)];
        painted.push(...next);
        used += length(next);
        if (painted.at(-1)[0] === '…') return painted;
    }

    if (tree.count < 0 || tree.count > tree.parts.length) painted.push([' …', null]);
    return [...painted, [around[1], null]];
}

/** A value as code is laid out, over as many lines as it takes to be no wider than asked. */
export function pretty(trees, id, width = 72, indent = 0) {
    const tree = trees[id];
    const around = openedUp(tree);
    // Painting stops soon after the width, which is enough to tell whether the whole fits.
    const line = paint(trees, id, width - indent + 1);
    if (!around || indent + length(line) <= width) return line;

    const inside = indent + around[0].length;
    const laid = [[around[0], null]];
    for (const [i, part] of tree.parts.entries()) {
        if (i) laid.push([`\n${' '.repeat(inside)}`, null]);
        const key = keyOf(tree, part);
        laid.push(...key, ...pretty(trees, part.tree, width, inside + length(key)));
    }

    return [...laid, [around[1], null]];
}

export function size(tree) {
    if (!tree.parts) return '';
    if (tree.count < 0) return 'lazy';
    const thing = keyed.has(tree.kind) ? 'key' : 'item';
    return `${tree.count} ${thing}${tree.count === 1 ? '' : 's'}`;
}

export const expandable = tree => Boolean(tree?.parts?.length);

const firstShown = 8;
const shownMore = 20;

/**
 * The rows of a panel: one for each value, and one for each thing in a row that is open. before is the values of the
 * step before, or null. open has the ids of the rows that are open, and shown how many parts of one are wanted.
 */
export function rows(trees, values, before, { open = new Set(), shown = new Map() }) {
    const made = [];

    function add(row, was) {
        const tree = trees[row.tree];
        const isOpen = expandable(tree) && open.has(row.id);
        made.push({
            ...row,
            expandable: expandable(tree),
            open: isOpen,
            size: tree ? size(tree) : '',
            painted: row.painted ?? paint(trees, row.tree, 80),
        });
        if (!isOpen) return;

        const old = new Map(trees[was]?.parts?.map(part => [part.key, part.tree]));
        const wanted = shown.get(row.id) ?? firstShown;
        for (const [i, part] of tree.parts.slice(0, wanted).entries()) {
            add({
                id: `${row.id}/${part.key}`,
                root: row.root,
                path: [...row.path, i],
                depth: row.depth + 1,
                key: part.key,
                tree: part.tree,
                expression: expressionFor(row.expression, part),
                changed: was != null && old.get(part.key) !== part.tree,
            }, old.get(part.key));
        }

        const depth = row.depth + 1;
        const left = tree.parts.length - wanted;
        if (left > 0) {
            made.push({ depth, more: { id: row.id, count: wanted + shownMore, words: `Show ${Math.min(left, shownMore)} more of ${left}` } });
        } else if (tree.count < 0) {
            made.push({ depth, note: 'The rest has not been produced' });
        } else if (tree.count > tree.parts.length) {
            made.push({ depth, note: `${tree.count - tree.parts.length} more were not recorded` });
        }
    }

    for (const [index, value] of values.entries()) {
        const old = before?.find(each => each.name === value.name);
        const recorded = value.tree != null;
        add({
            id: value.name,
            root: index,
            path: [],
            depth: 0,
            key: value.name,
            tree: value.tree,
            expression: value.name,
            failed: value.failed,
            // What was written in place of a value, such as why there is none, is not code.
            painted: recorded ? undefined : [[value.value, 'plain']],
            changed: before !== null && (old?.tree !== value.tree || old?.value !== value.value),
        }, old?.tree);
    }

    return made;
}

/** What is in a value as rows and columns: a column for each key of maps that are alike, or else one for the values. */
export function table(trees, id) {
    const tree = trees[id];
    const records = tree.parts.every(part => keyed.has(trees[part.tree].kind) && expandable(trees[part.tree]));
    const columns = records
        ? [...new Set(tree.parts.flatMap(part => trees[part.tree].parts.map(inner => inner.key)))]
        : ['value'];

    return {
        columns: [keyed.has(tree.kind) ? 'key' : '#', ...columns],
        rows: tree.parts.map((part, i) => ({
            key: part.key,
            cells: !records ? [{ tree: part.tree, path: [i] }] : columns.map(column => {
                const at = trees[part.tree].parts.findIndex(inner => inner.key === column);
                return at < 0 ? null : { tree: trees[part.tree].parts[at].tree, path: [i, at] };
            }),
        })),
    };
}
