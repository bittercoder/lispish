import assert from 'node:assert/strict';
import { test } from 'node:test';
import { applyCompletion, briefOf, atEndOfInput, changeBetween, createHistory, historyStep, kindMark, overflow, splitSegments, elbow, prompt, stepSelection } from '../../src/Lispish.Wasm/wwwroot/repl-logic.js';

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
    assert.equal(prompt(null), '> ');
    assert.equal(prompt('shapes'), 'shapes> ');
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

test('coloured parts are split where the current part starts and ends', () => {
    const parts = [['(', 'bracket1'], ['f a ', null], ['bc', 'keyword']];
    assert.deepEqual(splitSegments(parts, 3, 6), [
        [['(', 'bracket1'], ['f ', null]],
        [['a ', null], ['b', 'keyword']],
        [['c', 'keyword']],
    ]);
});

test('an elbow drops from a part, turns under its line and runs into the call below', () => {
    const slot = { left: 100, width: 40, bottom: 20 };
    const line = { left: 50, top: 30, height: 10 };
    assert.deepEqual(elbow(slot, 24, line, { left: 10, top: 0 }), { d: 'M 100 20 V 24 H 28 V 35 H 37', x: 37, y: 35 });
});

test('a detail is cut before its doc', () => {
    assert.equal(briefOf('(- x & more) - Subtracts.'), '(- x & more)');
    assert.equal(briefOf('key of Flow'), 'key of Flow');
    assert.equal(briefOf('Text.', 'built-in-type'), '');
    assert.equal(briefOf('(defrecord order [item])', 'record-type'), '(defrecord order [item])');
    assert.equal(briefOf('(def total (reduce - 0 xs))'), '(def total (reduce - 0 xs))');
});
