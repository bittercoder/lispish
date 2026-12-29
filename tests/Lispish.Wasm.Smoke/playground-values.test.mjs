import assert from 'node:assert/strict';
import { test } from 'node:test';
import { coloured, paint, pretty, rows, size, sources, table } from '../../src/Lispish.Wasm/wwwroot/playground-values.js';

// Builds recorded trees as Exports.RecordAsync gives them.
function recording() {
    const trees = [];
    const add = tree => trees.push(tree) - 1;
    const leaf = (text, kind = 'atom') => add({ kind, text, parts: null, count: 0, name: null });
    const of = (kind, parts, count = parts.length, name = null) => add({ kind, text: `${kind}…`, parts, count, name });
    const numbered = (kind, call, ...ids) =>
        of(kind, ids.map((tree, i) => ({ key: `${i}`, tree, before: call && `(${call} `, after: call && ` ${i})` })));
    const map = entries => of('map', Object.entries(entries)
        .map(([key, tree]) => ({ key, tree, before: '(get ', after: ` ${key})` })));
    return { trees, leaf, of, numbered, map };
}

const text = parts => parts.map(([part]) => part).join('');
const classes = parts => parts.filter(([, name]) => name).map(([part, name]) => `${part}:${name}`);
const value = (name, tree) => ({ name, value: 'as written', tree });

// Stands for the runtime's highlighter: it colours brackets and strings, one still open running to the end.
function highlight(text) {
    const spans = [];
    for (const { 0: found, index } of text.matchAll(/"[^"]*("|$)|[([{}\])]/g))
        spans.push({ start: index, length: found.length, class: found.startsWith('"') ? 'string' : 'bracket1' });
    return spans;
}

test('a value is coloured as the runtime colours the text of it', () => {
    const { trees, leaf, numbered, map } = recording();
    const id = map({ ':a': numbered('vector', 'get', leaf('"fig"'), leaf('#<function f>')) });

    const parts = paint(trees, id);

    assert.equal(text(parts), '{:a ["fig" #<function f>]}');
    assert.deepEqual(classes(coloured(parts, highlight)),
        ['{:bracket1', '[:bracket1', '"fig":string', '#<function f>:opaque', ']:bracket1', '}:bracket1']);
});

test('a value that was cut short does not colour what comes after it', () => {
    const { trees, leaf, numbered } = recording();
    const parts = paint(trees, numbered('vector', 'get', leaf('["a long…'), leaf('[1]')));

    assert.deepEqual(sources(parts), ['[xxxxxxxxx [1]]', '["a long…']);
    assert.deepEqual(classes(coloured(parts, highlight)),
        ['[:bracket1', '[:bracket1', '"a long…:string', '[:bracket1', ']:bracket1', ']:bracket1']);
});

test('what the runtime is not asked to read is hidden from it', () => {
    const { trees, leaf, numbered } = recording();

    assert.deepEqual(sources(paint(trees, numbered('list', 'nth', leaf('#<f ">'), leaf('2')))), ['(xxxxxx 2)']);
});

test('a list written in shorthand is shown as it is written', () => {
    const { trees, leaf, of } = recording();
    const id = of('list', [{ key: '0', tree: leaf('quote') }, { key: '1', tree: leaf('word') }]);
    Object.assign(trees[id], { text: "'word", shorthand: true });

    assert.equal(text(paint(trees, id)), "'word");
    assert.equal(text(pretty(trees, id, 2)), "'word");
    assert.equal(rows(trees, [value('x', id)], null, {})[0].expandable, true);
});

test('each kind of collection has its brackets', () => {
    const { trees, leaf, of, numbered } = recording();
    const one = leaf('1');

    assert.equal(text(paint(trees, numbered('list', 'nth', one, one))), '(1 1)');
    assert.equal(text(paint(trees, numbered('set', null, one))), '#{1}');
    assert.equal(text(paint(trees, of('record', [{ key: ':x', tree: one }], 1, 'point'))), '#<point :x 1>');
    assert.equal(text(paint(trees, of('object', [{ key: 'Year', tree: one }], 1, 'DateTime'))), 'object…');
});

test('a long value is painted only as far as it can be seen', () => {
    const { trees, leaf, numbered } = recording();
    const id = numbered('vector', 'get', ...Array(100).fill(leaf('12345')));

    const painted = text(paint(trees, id, 20));

    assert.ok(painted.endsWith('…'), painted);
    assert.ok(painted.length < 30, painted);
});

test('a value too wide for a line is laid out over several', () => {
    const { trees, leaf, numbered, map } = recording();
    const words = numbered('vector', 'get', leaf('"banana"', 'string'), leaf('"cherry"', 'string'));
    const id = map({ ':name': leaf('fruit'), ':words': words });

    assert.equal(text(pretty(trees, id, 80)), '{:name fruit :words ["banana" "cherry"]}');
    assert.equal(text(pretty(trees, id, 16)), '{:name fruit\n :words ["banana"\n         "cherry"]}');
});

test('the size of a collection says how many keys or items it has', () => {
    const { trees, leaf, numbered, map, of } = recording();

    assert.equal(size(trees[map({ ':a': leaf('1') })]), '1 key');
    assert.equal(size(trees[numbered('vector', 'get', leaf('1'), leaf('2'))]), '2 items');
    assert.equal(size(trees[of('list', [], -1)]), 'lazy');
    assert.equal(size(trees[leaf('1')]), '');
});

test('a row is shown for each variable, and for what is in one that is open', () => {
    const { trees, leaf, numbered, map } = recording();
    const id = map({ ':nodes': numbered('vector', 'get', leaf('1')), ':name': leaf('fruit') });

    const shown = rows(trees, [value('x', id)], null, { open: new Set(['x', 'x/:nodes']) });

    assert.deepEqual(shown.map(r => `${r.depth} ${r.key} ${r.expression}`), [
        '0 x x',
        '1 :nodes (get x :nodes)',
        '2 0 (get (get x :nodes) 0)',
        '1 :name (get x :name)',
    ]);
    assert.deepEqual(shown.map(r => r.expandable), [true, true, false, false]);
});

test('a part that no program can get at has no expression, nor has what is in it', () => {
    const { trees, leaf, numbered } = recording();
    const id = numbered('set', null, numbered('vector', 'get', leaf('1')));

    const shown = rows(trees, [value('x', id)], null, { open: new Set(['x', 'x/0']) });

    assert.deepEqual(shown.map(r => r.expression), ['x', null, null]);
});

test('a value without a tree is one row of what was written', () => {
    const [row] = rows([], [{ name: '(oops', value: 'not a complete expression', failed: true, tree: null }], null, {});

    assert.equal(text(row.painted), 'not a complete expression');
    assert.equal(row.failed, true);
    assert.equal(row.expandable, false);
});

test('what has changed since the step before is marked, inside a value too', () => {
    const { trees, leaf, map } = recording();
    const same = leaf('1'); // the recorder keeps one tree for values that are alike
    const before = map({ ':a': same, ':b': leaf('2') });
    const now = map({ ':a': same, ':b': leaf('3'), ':c': leaf('4') });

    const shown = rows(trees, [value('x', now), value('y', before)], [value('x', before), value('y', before)],
        { open: new Set(['x']) });

    assert.deepEqual(shown.filter(r => r.changed).map(r => r.key), ['x', ':b', ':c']);
});

test('a long collection shows its first items, and more when asked', () => {
    const { trees, leaf, numbered, of } = recording();
    const id = numbered('vector', 'get', ...Array(30).fill(leaf('1')));

    const first = rows(trees, [value('x', id)], null, { open: new Set(['x']) });
    const second = rows(trees, [value('x', id)], null, { open: new Set(['x']), shown: new Map([['x', 28]]) });

    assert.equal(first.length, 10);
    assert.deepEqual(first.at(-1).more, { id: 'x', count: 28, words: 'Show 20 more of 22' });
    assert.equal(second.at(-1).more.words, 'Show 2 more of 2');

    const long = of('vector', trees[id].parts, 1000);
    const all = rows(trees, [value('x', long)], null, { open: new Set(['x']), shown: new Map([['x', 30]]) });
    assert.equal(all.at(-1).note, '970 more were not recorded');
});

test('maps that are alike make a table with a column for each key', () => {
    const { trees, leaf, numbered, map } = recording();
    const row = (fruit, qty) => map({ ':fruit': leaf(fruit), ':qty': leaf(qty) });
    const id = numbered('vector', 'get', row('fig', '1'), row('kiwi', '2'));

    const made = table(trees, id);

    assert.deepEqual(made.columns, ['#', ':fruit', ':qty']);
    assert.deepEqual(made.rows.map(r => [r.key, ...r.cells.map(c => trees[c.tree].text)]),
        [['0', 'fig', '1'], ['1', 'kiwi', '2']]);
    assert.deepEqual(made.rows[1].cells[1].path, [1, 1]);
});

test('other collections make a table of their keys and values', () => {
    const { trees, leaf, numbered, map } = recording();

    assert.deepEqual(table(trees, map({ ':a': leaf('1') })).columns, ['key', 'value']);
    assert.deepEqual(table(trees, numbered('list', 'nth', leaf('1'))).columns, ['#', 'value']);
});
