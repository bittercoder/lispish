// What the documentation's search finds, and in what order.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { buildIndex, search, tokenize } from '../../src/Lispish.Site/search.js';

const data = {
    pages: [
        { url: 'index.html', title: 'Welcome', chapter: '' },
        { url: 'functions.html', title: 'Functions', chapter: 'Lisp for C# developers' },
        { url: 'collections.html', title: 'Collections', chapter: 'Sequences and collections' },
        { url: 'macros.html', title: 'Macros', chapter: 'Macros' },
    ],
    entries: [
        { page: 0, id: 'welcome', heading: 'Welcome', text: 'Lispish is a Lisp for .NET.', code: '' },
        { page: 1, id: 'functions', heading: 'Functions', text: 'Functions are values you name with define.', code: '' },
        { page: 1, id: 'defining', heading: 'Defining a function', text: 'define defines a function. It returns the last expression.', code: '(define (area w h) (* w h))' },
        { page: 1, id: 'optional', heading: 'Optional and keyword parameters', text: 'After the required parameters, &optional starts parameters that may be left out.', code: '(define (greet name &optional greeting) name)' },
        { page: 2, id: 'collections', heading: 'Collections', text: 'Lists, vectors, dictionaries and sets.', code: '' },
        { page: 2, id: 'atoms', heading: 'Atoms', text: 'An atom holds a value that changes.', code: '(define counter (atom 0))\n(swap! counter inc)' },
        { page: 2, id: 'string-join', heading: 'Joining strings', text: 'Use string-join to put strings together.', code: '(string-join ", " (list "a" "b"))' },
        { page: 3, id: 'macros', heading: 'Macros', text: 'A macro rewrites code before it is run. Functions are not macros.', code: '' },
    ],
};
const index = buildIndex(data);
const ids = results => results.map(result => result.entry.id);

test('words are split on spaces and brackets, and symbols keep their punctuation', () => {
    assert.deepEqual(tokenize('(swap! counter inc)'), ['swap!', 'counter', 'inc']);
    assert.deepEqual(tokenize('  &optional  '), ['&optional']);
    assert.deepEqual(tokenize('Defining a Function'), ['defining', 'a', 'function']);
});

test('a hyphenated name is found by its whole and by its parts', () => {
    assert.deepEqual(ids(search(index, 'string-join'))[0], 'string-join');
    assert.ok(ids(search(index, 'join')).includes('string-join'));
});

test('nothing is found for nothing, or for a word that is not there', () => {
    assert.deepEqual(search(index, ''), []);
    assert.deepEqual(search(index, '   '), []);
    assert.deepEqual(search(index, 'zebra'), []);
});

test('a heading is preferred to a mention in text', () => {
    // "functions" is a heading of one page and in the text of another.
    assert.deepEqual(ids(search(index, 'functions')).slice(0, 2), ['functions', 'macros']);
});

test('a word that a heading starts with is found as it is typed', () => {
    assert.equal(ids(search(index, 'mac'))[0], 'macros');
    assert.equal(ids(search(index, 'collec'))[0], 'collections');
});

test('every word has to be found, but not in the same place', () => {
    assert.deepEqual(ids(search(index, 'atom swap')), ['atoms']);
    assert.deepEqual(ids(search(index, 'optional zebra')), []);
});

test('a symbol is found in code, by its name with or without its marker', () => {
    assert.equal(ids(search(index, '&optional'))[0], 'optional');
    assert.equal(ids(search(index, 'optional'))[0], 'optional');
    assert.ok(ids(search(index, 'swap!')).includes('atoms'));
});

test('a name that is code is found, though it only appears in code', () => {
    assert.ok(ids(search(index, 'greet')).includes('optional'));
});

test('the title of a page finds what is in it, with its own entry first', () => {
    assert.deepEqual(ids(search(index, 'collections')).slice(0, 3), ['collections', 'atoms', 'string-join']);
});

test('upper case does not matter', () => assert.deepEqual(ids(search(index, 'ATOM')), ids(search(index, 'atom'))));

test('a result says where it is, and shows the words found in text with their places marked', () => {
    const [result] = search(index, 'rewrites');
    assert.equal(result.entry.id, 'macros');
    assert.equal(result.page.title, 'Macros');
    assert.equal(result.url, 'macros.html#macros');
    assert.equal(result.snippet.kind, 'text');
    const { text, ranges } = result.snippet;
    assert.deepEqual(ranges.map(([from, to]) => text.slice(from, to)), ['rewrites']);
});

test('where only code has the word, the line of code is shown', () => {
    const result = search(index, 'swap!').find(result => result.entry.id === 'atoms');
    assert.equal(result.snippet.kind, 'code');
    assert.equal(result.snippet.text, '(swap! counter inc)');
    assert.deepEqual(result.snippet.ranges, [[1, 6]]);
});

test('a long text is cut around the word, with an ellipsis where it is cut', () => {
    const long = { pages: [{ url: 'a.html', title: 'A', chapter: '' }], entries: [
        { page: 0, id: 'x', heading: 'X', text: 'word '.repeat(60) + 'needle ' + 'word '.repeat(60), code: '' }] };
    const { snippet } = search(buildIndex(long), 'needle')[0];
    assert.ok(snippet.text.length < 200);
    assert.ok(snippet.text.startsWith('…') && snippet.text.endsWith('…'));
    assert.deepEqual(snippet.ranges.map(([from, to]) => snippet.text.slice(from, to)), ['needle']);
});

test('the heading has its words marked too', () => {
    const [result] = search(index, 'defin');
    assert.equal(result.entry.id, 'defining');
    assert.deepEqual(result.headingRanges.map(([from, to]) => result.entry.heading.slice(from, to)), ['Defin']);
});

test('no page has more than three results, and there are no more than the limit', () => {
    const many = { pages: [{ url: 'a.html', title: 'A', chapter: '' }, { url: 'b.html', title: 'B', chapter: '' }],
        entries: Array.from({ length: 10 }, (_, i) => ({ page: i % 2, id: `e${i}`, heading: `Thing ${i}`, text: 'thing', code: '' })) };
    const found = search(buildIndex(many), 'thing', 5);
    assert.equal(found.length, 5);
    assert.ok(found.filter(result => result.page.url === 'a.html').length <= 3);
});
