import assert from 'node:assert/strict';
import { test } from 'node:test';
import { changedNames, firstStop, hint, nextBreakpoint, nodeCounts, stepOver, story } from '../../src/Lispish.Wasm/wwwroot/playground-logic.js';

const frame = call => ({ name: call, call, line: 1 });
const line = (number, ...calls) => ({ kind: 'line', line: number, stack: [...calls, '<top-level>'].map(frame) });
const returned = (call, value, ...calls) => ({ ...line(4, ...calls), kind: 'return', returned: { name: call, value } });
const node = (name, item) => ({ ...line(3), kind: 'node', node: name, item });
const end = { ...line(9), kind: 'end' };

const run = [
    line(1), line(6), line(2, '(f 2)'), line(4, '(f 2)'), line(2, '(f 1)', '(f 2)'),
    returned('(f 1)', '1', '(f 1)', '(f 2)'), returned('(f 2)', '2', '(f 2)'), line(7), end,
];

test('stepping over passes what is called, and stops at the return of the call it is in', () => {
    assert.equal(stepOver(run, 3), 6);
    assert.equal(stepOver(run, 1), 7);
    assert.equal(stepOver(run, 8), 8);
});

test('the next breakpoint is the next line or node that has one, or else the end', () => {
    assert.equal(nextBreakpoint(run, 0, new Set([2]), new Set()), 2);
    assert.equal(nextBreakpoint(run, 2, new Set([2]), new Set()), 4);
    assert.equal(nextBreakpoint(run, 4, new Set([2]), new Set()), 8);
    assert.equal(nextBreakpoint([node('a', '1'), node('b', '1'), end], 0, new Set(), new Set(['b'])), 1);
});

test('a debugger starts at the first breakpoint, or at the start', () => {
    assert.equal(firstStop(run, new Set([6]), new Set()), 1);
    assert.equal(firstStop(run, new Set(), new Set()), 0);
    assert.equal(firstStop(run, new Set([50]), new Set()), 0);
});

test('each step is told in a sentence', () => {
    assert.equal(story(run, 0, []), 'Line 1 is next.');
    assert.equal(story(run, 2, []), '(f 2) starts.');
    assert.equal(story(run, 3, []), 'Line 4 is next.');
    assert.equal(story(run, 5, []), '(f 1) gave back 1.');
    assert.equal(story([node('shout', '"fig"')], 0, []), '"fig" enters shout.');
    assert.equal(story(run, 8, []), 'Finished. Drag the slider to go back to any moment.');
    assert.equal(story(run, 8, [{ kind: 'error' }]), 'The program stopped with an error.');
});

test('the note beside the line says what has just happened there', () => {
    assert.equal(hint(run, 2), '(f 2)');
    assert.equal(hint(run, 5), '→ 1');
    assert.equal(hint([node('shout', '"fig"')], 0), 'item = "fig"');
    assert.equal(hint(run, 0), '');
});

test('what has changed since the step before is marked', () => {
    const before = [{ name: 'a', value: '1' }, { name: 'b', value: '2' }];
    assert.deepEqual(changedNames(before, [{ name: 'a', value: '1' }, { name: 'b', value: '3' }, { name: 'c', value: '4' }]), new Set(['b', 'c']));
});

test('each node of a flow is counted as far as the step shown', () => {
    const flow = [node('a', '1'), node('b', '1'), node('a', '2')];
    assert.deepEqual(nodeCounts(flow, 1), new Map([['a', 1], ['b', 1]]));
    assert.deepEqual(nodeCounts(flow, 2), new Map([['a', 2], ['b', 1]]));
});
