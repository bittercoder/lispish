import assert from 'node:assert/strict';
import { test } from 'node:test';
import { segments, shiftSpans, spansOfParts } from '../../src/Lispish.Wasm/wwwroot/highlight.js';
import { outputLine } from '../../src/Lispish.Wasm/wwwroot/lispish-editor.js';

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
        [span(0, 1, 'bracket1'), span(1, 2), span(6, 3, 'string')]);
});

test('text that has no colour gives no spans', () => assert.deepEqual(spansOfParts([['plain', null]]), []));

// A document that only remembers what was made of it, for the parts that build elements.
function fakeElement(tag) {
    const element = {
        tag, children: [], listeners: {}, attributes: {},
        setAttribute(name, value) { element.attributes[name] = value; },
        append(...children) { element.children.push(...children); },
        addEventListener(type, listener) { element.listeners[type] = listener; },
    };
    return element;
}

test('an error that can be put right has a button for each fix, which gives the code with the fix made', () => {
    globalThis.document = { createElement: fakeElement };
    try {
        const applied = [];
        const line = outputLine('error', 'nope', { spans: [], fixes: [{ title: 'Did you mean not?', source: '(not 1)' }] },
            source => applied.push(source));
        const button = line.children.at(-2);
        assert.deepEqual([button.tag, button.children, button.attributes.title], ['button', ['Apply fix'], 'Did you mean not?\nClick to put the suggested fix in the editor']);
        button.listeners.click();
        assert.deepEqual(applied, ['(not 1)']);

        const two = outputLine('error', 'nope', { spans: [], fixes: [{ title: 'a?', source: 'a' }, { title: 'b?', source: 'b' }] },
            () => { });
        assert.deepEqual(two.children.slice(-3, -1).map(b => b.children[0]), ['Apply: a?', 'Apply: b?']);
    } finally {
        delete globalThis.document;
    }
});
