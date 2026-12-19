import assert from 'node:assert/strict';
import { test } from 'node:test';
import { segments, shiftSpans, spansOfParts } from '../../src/Lispish.Wasm/wwwroot/highlight.js';

const span = (start, length, cls = 'head') => ({ start, length, class: cls });

test('the text is cut into the highlighted parts and the rest', () => {
    assert.deepEqual(segments('(ab c)', [span(0, 1, 'bracket1'), span(1, 2)]),
        [['(', 'bracket1'], ['ab', 'head'], [' c)', null]]);
});

test('spans that the text no longer reaches are cut short', () => {
    assert.deepEqual(segments('ab', [span(1, 5), span(9, 1)]), [['a', null], ['b', 'head']]);
});

test('spans after an edit move with it, until the text is highlighted again', () => {
    assert.deepEqual(shiftSpans([span(0, 1), span(4, 2)], '(a) bb', '(aXY) bb'), [span(0, 1), span(6, 2)]);
    assert.deepEqual(shiftSpans([span(0, 1), span(4, 2)], '(a) bb', '() bb'), [span(0, 1), span(3, 2)]);
});

test('a span that is typed in grows, and one that is deleted goes', () => {
    assert.deepEqual(shiftSpans([span(0, 4, 'string')], '"ab"', '"aXb"'), [span(0, 5, 'string')]);
    assert.deepEqual(shiftSpans([span(1, 2)], '(ab)', '()'), []);
});

test('a page that was coloured when it was built gives the spans it was coloured with', () => {
    assert.deepEqual(spansOfParts([['(', 'bracket1'], ['ab', 'head'], [' c)', null], ['"x"', 'string']]),
        [span(0, 1, 'bracket1'), span(1, 2), span(7, 3, 'string')]);
});

test('text that has no colour gives no spans', () => assert.deepEqual(spansOfParts([['plain', null]]), []));
