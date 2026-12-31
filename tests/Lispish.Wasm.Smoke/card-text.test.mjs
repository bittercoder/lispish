import assert from 'node:assert/strict';
import { test } from 'node:test';
import { codeParts, summaryAndRest } from '../../src/Lispish.Wasm/wwwroot/card-text.js';

const marked = text => codeParts(text).filter(([, kind]) => kind).map(([part, kind]) => `${kind} ${part}`);

test('keywords, calls, literals and names that read as code are marked in a doc', () => {
    assert.deepEqual(marked(':when keeps items, and :let binds names.'), ['keyword :when', 'keyword :let']);
    assert.deepEqual(marked('Like (f (g x)), or (ch/map f option... in).'), ['code (f (g x))', 'code (ch/map f option... in)']);
    assert.deepEqual(marked('Gives nil unless nil? or swap! say true; `template works.'),
        ['literal nil', 'code nil?', 'code swap!', 'literal true', 'code `template']);
    assert.deepEqual(marked('Stops *out* at ~x.'), ['code *out*', 'code ~x']);
});

test('an aside in brackets is left as prose', () => {
    for (const aside of ['(a list or vector)', '(Parinfer\'s Smart Mode)', '(default 0)', '(cancelled, if it is still waiting)',
        '(consumer order, then input position)', '(500 unless given)'])
        assert.ok(!marked(`Takes it ${aside}.`).some(part => part.startsWith('code (')), aside);
    assert.deepEqual(marked('Takes it (a map with :rate).'), ['keyword :rate']);
});

test('the parts of a doc are all of it, in order', () => {
    const doc = 'A (f x) of :a, or nil. Is it? Yes!';
    assert.equal(codeParts(doc).map(([part]) => part).join(''), doc);
});

test('the first sentence of a doc is what it is for', () => {
    assert.deepEqual(summaryAndRest('Formats with .NET String.Format. More (e.g. this) follows.'),
        ['Formats with .NET String.Format.', ['More (e.g. this) follows.']]);
    assert.deepEqual(summaryAndRest('Frobs x.\nAt length.\n\nAnd again.'), ['Frobs x.', ['At length.', 'And again.']]);
    assert.deepEqual(summaryAndRest('No stop'), ['No stop', []]);
    assert.deepEqual(summaryAndRest('Gives name? to test with. More.'), ['Gives name? to test with.', ['More.']]);
    assert.deepEqual(summaryAndRest('Is it so? Yes.'), ['Is it so?', ['Yes.']]);
});
