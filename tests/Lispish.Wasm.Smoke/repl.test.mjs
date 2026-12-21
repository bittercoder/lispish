import assert from 'node:assert/strict';
import { test } from 'node:test';
import { applyCompletion, atEndOfInput, changeBetween, createHistory, historyStep, kindMark, overflow, signatureParts, prompt, stepSelection, typedAfter } from '../../src/Lispish.Wasm/wwwroot/repl-logic.js';

test('history steps back and forward, and keeps what was being typed', () => {
    const history = createHistory();
    history.add('one');
    history.add('two');
    assert.equal(history.previous('dra'), 'two');
    assert.equal(history.previous('two'), 'one');
    assert.equal(history.previous('one'), null);
    assert.equal(history.next('one'), 'two');
    assert.equal(history.next('two'), 'dra');
    assert.equal(history.next('dra'), null);
});

test('adding to the history starts again from the end', () => {
    const history = createHistory();
    assert.equal(history.previous(''), null);
    history.add('one');
    history.add('two');
    history.previous('');
    history.previous('two');
    history.add('three');
    assert.equal(history.previous(''), 'three');
});

test('the history holds only so much', () => {
    const history = createHistory(2);
    for (const entry of ['a', 'b', 'c']) history.add(entry);
    assert.equal(history.previous(''), 'c');
    assert.equal(history.previous('c'), 'b');
    assert.equal(history.previous('b'), null);
});

test('up and down recall only from the first and last lines, so as to leave the cursor free in the rest', () => {
    const text = 'ab\ncd\nef';
    assert.equal(historyStep('ArrowUp', text, 2, 2), 'previous');
    assert.equal(historyStep('ArrowUp', text, 3, 3), null);
    assert.equal(historyStep('ArrowDown', text, 6, 6), 'next');
    assert.equal(historyStep('ArrowDown', text, 5, 5), null);
    assert.equal(historyStep('ArrowUp', '', 0, 0), 'previous');
    assert.equal(historyStep('ArrowUp', text, 0, 2), null); // a selection is being made or left
    assert.equal(historyStep('ArrowLeft', text, 0, 0), null);
});

test('the oldest of the scrollback goes when there is too much, but never the newest', () => {
    const limits = { entries: 3, characters: 10 };
    assert.equal(overflow([1, 1, 1], limits), 0);
    assert.equal(overflow([1, 1, 1, 1, 1], limits), 2);
    assert.equal(overflow([6, 3, 4], limits), 1);
    assert.equal(overflow([2, 50], limits), 1);
});

test('the prompt names the module, if there is one', () => {
    assert.equal(prompt(null), 'lispish> ');
    assert.equal(prompt('shapes'), 'shapes> ');
});

test('what is typed after an Enter is kept when the input before it is evaluated', () => {
    assert.equal(typedAfter('(f)', 3, '(f)\n'), '');
    assert.equal(typedAfter('(f)', 3, '(f)\n(g'), '(g');
    assert.equal(typedAfter('(f 1)', 4, '(f 1\nab)'), 'ab'); // Enter before the last bracket
    assert.equal(typedAfter('(f)', 3, '(changed)'), null); // edited elsewhere, so left as it is
});

test('taking a completion replaces the text from where it starts to the cursor', () => {
    assert.deepEqual(applyCompletion('(fo bar)', 1, 3, 'format'), { text: '(format bar)', cursor: 7 });
});

test('Up and Down move through the suggestions and round again, and start from the ends', () => {
    assert.equal(stepSelection(0, 3, 'ArrowDown'), 1);
    assert.equal(stepSelection(2, 3, 'ArrowDown'), 0);
    assert.equal(stepSelection(0, 3, 'ArrowUp'), 2);
});

test('each kind of name has a short mark, and what is not known has none', () => {
    assert.equal(kindMark('function'), 'ƒ');
    assert.equal(kindMark('macro'), 'm');
    assert.equal(kindMark('local'), 'l');
    assert.equal(kindMark('keyword'), ':');
    assert.equal(kindMark('something-new'), '·');
    assert.equal(kindMark(null), '');
    assert.equal(kindMark(undefined), '');
});

test('a signature is cut into what comes before the parameter being written, that parameter, and what follows', () => {
    const call = { label: '(f a b)', parameters: [[3, 4], [5, 6]], active: 1 };
    assert.deepEqual(signatureParts(call), ['(f a ', 'b', ')']);
    assert.deepEqual(signatureParts({ ...call, active: 0 }), ['(f ', 'a', ' b)']);
    assert.deepEqual(signatureParts({ ...call, active: 5 }), ['(f a b)', '', '']); // no such parameter: nothing marked
    assert.deepEqual(signatureParts({ label: '(f)', parameters: [], active: 0 }), ['(f)', '', '']);
});

test('the change between two texts is the part in the middle that differs', () => {
    assert.deepEqual(changeBetween('(foo)', '(foo))'), { start: 5, end: 5, insert: ')' });
    assert.deepEqual(changeBetween('(a (b\n  c', '(a (b)\n  c'), { start: 5, end: 5, insert: ')' });
    assert.deepEqual(changeBetween('(a)  ', '(a)'), { start: 3, end: 5, insert: '' });
    assert.deepEqual(changeBetween('abc', 'abc'), null);
});

test('input is at its end when only brackets and spaces follow the cursor', () => {
    assert.equal(atEndOfInput('(+ 1 2))', 6), true);
    assert.equal(atEndOfInput('(+ 1 2) ', 4), false);
    assert.equal(atEndOfInput('(defn f [x]\n  (inc x))', 11), false);
    assert.equal(atEndOfInput('(+ 1 2)\n', 7), true);
});
