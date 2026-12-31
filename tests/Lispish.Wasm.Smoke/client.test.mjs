// Tests the parts of the page's scripts that need neither a browser nor the runtime.
//   node --test tests/Lispish.Wasm.Smoke/*.test.mjs
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { createRuntime, Stopped } from '../../src/Lispish.Wasm/wwwroot/lispish-client.js';
import { limitOutput } from '../../src/Lispish.Wasm/wwwroot/output-limit.js';
import { rules } from '../../src/Lispish.Wasm/wwwroot/highlight.js';

class FakeWorker {
    static all = [];
    sent = [];
    terminated = false;
    constructor() { FakeWorker.all.push(this); }
    postMessage(message) { this.sent.push(message); }
    terminate() { this.terminated = true; }
    say(data) { this.onmessage({ data }); }
}

function runtime() {
    FakeWorker.all = [];
    return createRuntime({ createWorker: () => new FakeWorker() });
}
const worker = () => FakeWorker.all.at(-1);

test('no worker is started until there is something to do', () => {
    const lispish = runtime();
    assert.equal(FakeWorker.all.length, 0);
    lispish.start();
    lispish.start();
    assert.equal(FakeWorker.all.length, 1);
});

test('the state says when the runtime is ready', () => {
    const lispish = runtime();
    const states = [];
    lispish.subscribe(state => states.push(state));
    lispish.start();
    worker().say({ type: 'ready' });
    assert.deepEqual(states, ['idle', 'loading', 'ready']);
});

test('a run streams its output, also after it is done', async () => {
    const lispish = runtime();
    const output = [];
    const run = lispish.run('(f)', (kind, text) => output.push([kind, text]));
    const { id, method, args } = worker().sent[0];
    assert.deepEqual([method, args], ['RunAsync', ['(f)', 0]]);
    worker().say({ type: 'output', id, kind: 'printed', text: 'a' });
    worker().say({ type: 'done', id });
    await run.done;
    worker().say({ type: 'output', id, kind: 'printed', text: 'late' });
    assert.deepEqual(output, [['printed', 'a'], ['printed', 'late']]);
    run.dispose();
    worker().say({ type: 'output', id, kind: 'printed', text: 'unheard' });
    assert.equal(output.length, 2);
});

test('a run can be given a limit on its steps', () => {
    const lispish = runtime();
    lispish.run('(f)', () => { }, 5000);
    assert.deepEqual(worker().sent[0].args, ['(f)', 5000]);
});

test('a call resolves with its result', async () => {
    const lispish = runtime();
    const highlighted = lispish.highlight('(f)');
    worker().say({ type: 'done', id: worker().sent[0].id, result: '[{"start":0,"length":1,"class":"bracket1"}]' });
    assert.deepEqual(await highlighted, [{ start: 0, length: 1, class: 'bracket1' }]);
});

test('everything can be asked for, before a letter is typed', async () => {
    const lispish = runtime();
    lispish.complete('(', 1, true);
    assert.deepEqual(worker().sent[0].args, ['(', 1, true]);
});

test('completions are asked for at the cursor, and come back as a start and items', async () => {
    const lispish = runtime();
    const asked = lispish.complete('(fo', 3);
    const { method, args } = worker().sent[0];
    assert.deepEqual([method, args], ['Complete', ['(fo', 3, false]]);
    worker().say({ type: 'done', id: worker().sent[0].id, result: '{"start":1,"items":["for","format"],"details":["macro",null]}' });
    assert.deepEqual(await asked, { start: 1, items: ['for', 'format'], details: ['macro', null] });
});

test('the documentation of a name is asked for with the text it may be defined in', async () => {
    const lispish = runtime();
    const asked = lispish.documentation('map', '(ma', 3);
    const { method, args } = worker().sent[0];
    assert.deepEqual([method, args], ['Documentation', ['map', '(ma', 3]]);
    worker().say({ type: 'done', id: worker().sent[0].id, result: '{"signature":"(map f coll)","kind":"function"}' });
    assert.deepEqual(await asked, { signature: '(map f coll)', kind: 'function' });
    const unknown = lispish.documentation('nothing', '', 0);
    worker().say({ type: 'done', id: worker().sent[1].id, result: '' });
    assert.equal(await unknown, null);
});

test('how the calls around the cursor are written is asked for', async () => {
    const lispish = runtime();
    const asked = lispish.signatures('(map ', 5);
    assert.deepEqual([worker().sent[0].method, worker().sent[0].args], ['Signatures', ['(map ', 5]]);
    worker().say({ type: 'done', id: worker().sent[0].id, result: '[{"label":"(map f coll)","active":0}]' });
    assert.deepEqual(await asked, [{ label: '(map f coll)', active: 0 }]);
});

test('stop kills the worker, and the next run has another', async () => {
    const lispish = runtime();
    const run = lispish.run('(loop)', () => { });
    worker().say({ type: 'ready' });
    worker().say({ type: 'started', id: worker().sent[0].id });
    const first = worker();
    run.stop();
    await assert.rejects(run.done, Stopped);
    assert.equal(first.terminated, true);
    lispish.run('(f)', () => { });
    assert.notEqual(worker(), first);
    assert.equal(worker().sent.at(-1).args[0], '(f)');
});

test('stop sends the new worker what the old one had not started, except what was stopped', async () => {
    const lispish = runtime();
    const looping = lispish.run('(loop)', () => { });
    const waiting = lispish.run('(waiting)', () => { });
    const stopped = lispish.run('(stopped)', () => { });
    worker().say({ type: 'ready' });
    worker().say({ type: 'started', id: worker().sent[0].id });
    stopped.stop();
    await assert.rejects(stopped.done, Stopped);
    await assert.rejects(looping.done, Stopped);
    assert.deepEqual(worker().sent.map(m => m.args[0]), ['(waiting)']);
    worker().say({ type: 'done', id: worker().sent[0].id });
    await waiting.done;
});

test('disposing of a run that has ended leaves the worker alone', async () => {
    const lispish = runtime();
    const run = lispish.run('(f)', () => { });
    worker().say({ type: 'done', id: worker().sent[0].id });
    await run.done;
    run.dispose();
    assert.equal(worker().terminated, false);
});

test('a worker that cannot load fails what waits for it, and is replaced', async () => {
    const lispish = runtime();
    const states = [];
    lispish.subscribe(state => states.push(state));
    const run = lispish.run('(f)', () => { });
    worker().say({ type: 'failed', message: 'no network' });
    await assert.rejects(run.done, /no network/);
    assert.equal(states.at(-1), 'failed');
    lispish.run('(f)', () => { });
    assert.equal(FakeWorker.all.length, 2);
});

test('a runtime that breaks during a run is replaced', async () => {
    const lispish = runtime();
    const run = lispish.run('(deep)', () => { });
    const first = worker();
    first.say({ type: 'error', id: first.sent[0].id, message: 'Maximum call stack size exceeded' });
    await assert.rejects(run.done, /Maximum call stack/);
    assert.equal(first.terminated, true);
    assert.notEqual(worker(), first);
});

test('output is cut off after enough characters, saying so once', () => {
    const shown = [];
    const output = limitOutput((kind, text) => shown.push([kind, text]), { characters: 5, messages: 100 });
    output('printed', 'abc');
    output('printed', 'defg');
    output('printed', 'h');
    assert.deepEqual(shown.slice(0, 2), [['printed', 'abc'], ['printed', 'de']]);
    assert.equal(shown.length, 3);
    assert.equal(shown[2][0], 'truncated');
});

test('output is cut off after enough messages, clear included', () => {
    const shown = [];
    const output = limitOutput(kind => shown.push(kind), { characters: 1000, messages: 2 });
    for (let i = 0; i < 100; i++) output('clear', '');
    assert.deepEqual(shown, ['clear', 'clear', 'truncated']);
});

test('stopping while the runtime loads cancels the run and lets the loading go on', async () => {
    const lispish = runtime();
    const run = lispish.run('(f)', () => { });
    const { id } = worker().sent[0];
    run.stop();
    await assert.rejects(run.done, Stopped);
    assert.equal(worker().terminated, false);
    assert.deepEqual(worker().sent.at(-1), { cancel: id });
});

test('an error still arrives after output is cut off, up to a limit of its own', () => {
    const shown = [];
    const output = limitOutput((kind, text) => shown.push([kind, text]), { characters: 3, messages: 100 });
    output('printed', 'abcdef');
    output('error', 'Error: ' + 'x'.repeat(100_000));
    for (let i = 0; i < 100; i++) output('error', 'again');
    assert.deepEqual(shown.map(([kind]) => kind).slice(0, 3), ['printed', 'truncated', 'error']);
    assert.ok(shown[2][1].startsWith('Error: xxx'));
    assert.ok(shown.length < 20);
    assert.ok(shown.reduce((total, [, text]) => total + text.length, 0) < 20_000);
});

test('a worker that breaks after loading is a crash, not a failure to load', async () => {
    const lispish = runtime();
    const states = [];
    lispish.subscribe((state, message) => states.push([state, message]));
    const run = lispish.run('(f)', () => { });
    worker().say({ type: 'ready' });
    const first = worker();
    first.onerror({ message: 'boom' });
    await assert.rejects(run.done, /stopped working: boom/);
    assert.deepEqual(states.at(-1), ['crashed', 'The runtime stopped working: boom']);
    assert.equal(first.terminated, true);
    lispish.run('(f)', () => { });
    assert.notEqual(worker(), first);
});

test('an idle runtime that crashes tells its subscribers', () => {
    const lispish = runtime();
    const states = [];
    lispish.subscribe(state => states.push(state));
    lispish.start();
    worker().say({ type: 'ready' });
    worker().onerror({});
    assert.equal(states.at(-1), 'crashed');
});

test('a worker error while loading is a failure to load', () => {
    const lispish = runtime();
    const states = [];
    lispish.subscribe(state => states.push(state));
    lispish.start();
    worker().onerror({});
    assert.equal(states.at(-1), 'failed');
});

test('format asks the runtime to lay code out to a width', async () => {
    const lispish = runtime();
    const formatted = lispish.format('(a )', 60);
    const { id, method, args } = worker().sent[0];
    assert.deepEqual([method, args], ['Format', ['(a )', 60]]);
    worker().say({ type: 'done', id, result: '(a)' });
    assert.equal(await formatted, '(a)');
});

test('record gives the run as it is, with the colours of its errors read', async () => {
    const lispish = runtime();
    const run = lispish.record('(a)', ['x']);
    const { id, method, args } = worker().sent[0];
    assert.deepEqual([method, args], ['RecordAsync', ['(a)', '["x"]']]);
    worker().say({ type: 'done', id, result: JSON.stringify({ steps: [], output: [{ kind: 'error', text: 'no', spans: '[]' }] }) });
    assert.deepEqual((await run.done).output, [{ kind: 'error', text: 'no', spans: [] }]);
});

test('the colouring of an error goes with its text', () => {
    const shown = [];
    const output = limitOutput((...sent) => shown.push(sent));
    output('error', 'error: no', '[{"start":0,"length":5,"class":"label"}]');
    assert.deepEqual(shown, [['error', 'error: no', '[{"start":0,"length":5,"class":"label"}]']]);
});

test('the characters that draw a frame are told apart, to be drawn the height of the line', () => {
    assert.deepEqual(rules('1 │ (a)'), [['1 ', null], ['│', 'v'], [' (a)', null]]);
    assert.deepEqual(rules('┌─╭╰').map(([, name]) => name), ['tl', 'h', 'arc', 'bl']);
    assert.deepEqual(rules(''), []);
});

test('what the editor asks is answered by a worker of its own, apart from the one that runs code', async () => {
    const lispish = runtime();
    lispish.run('(f)', () => { });
    const runner = worker();
    const incomplete = lispish.isIncomplete('(f');
    const helper = worker();
    assert.notEqual(helper, runner);
    assert.deepEqual(helper.sent[0].method, 'IsIncomplete');
    assert.equal(runner.sent.length, 1);
    helper.say({ type: 'done', id: helper.sent[0].id, result: true });
    assert.equal(await incomplete, true);
    lispish.highlight('(f)');
    lispish.format('(f)', 60);
    lispish.complete('(f', 2);
    assert.equal(FakeWorker.all.length, 2);
    assert.deepEqual(helper.sent.map(m => m.method), ['IsIncomplete', 'Highlight', 'Format', 'Complete']);
});

test('what depends on what the REPL has defined is asked of the worker that ran it, once it is idle', async () => {
    const lispish = runtime();
    const run = lispish.replRun('(defn f [a] a)', () => { });
    const runner = worker();
    runner.say({ type: 'ready' });
    lispish.complete('(f', 2); // the runner is busy
    const helper = worker();
    assert.deepEqual(helper.sent.map(m => m.method), ['Complete']);
    runner.say({ type: 'done', id: runner.sent[0].id });
    await run.done;
    lispish.complete('(f', 2);
    lispish.signatures('(f ', 3);
    const described = lispish.documentation('f', '(f', 2);
    lispish.highlight('(f)');
    assert.deepEqual(runner.sent.map(m => m.method), ['ReplRunAsync', 'Complete', 'Signatures', 'Documentation']);
    assert.deepEqual(helper.sent.map(m => m.method), ['Complete', 'Highlight']);

    runner.say({ type: 'error', id: runner.sent.at(-1).id, message: 'no' });
    await assert.rejects(described, /no/);
    assert.equal(runner.terminated, false); // what was defined is kept
});

test('a worker that has replaced the one that ran the REPL is not asked about it', async () => {
    const lispish = runtime();
    const first = lispish.replRun('(def a 1)', () => { });
    worker().say({ type: 'ready' });
    worker().say({ type: 'done', id: worker().sent[0].id });
    await first.done;
    const second = lispish.replRun('(spin)', () => { });
    const stopped = assert.rejects(second.done, Stopped);
    second.stop();
    await stopped;
    const runner = worker();
    lispish.complete('(a', 2);
    assert.notEqual(worker(), runner);
});

test('stopping a run leaves the worker that answers the editor alone', async () => {
    const lispish = runtime();
    const run = lispish.run('(loop)', () => { });
    worker().say({ type: 'ready' });
    worker().say({ type: 'started', id: worker().sent[0].id });
    lispish.highlight('(f)');
    const helper = worker();
    run.stop();
    await assert.rejects(run.done, Stopped);
    assert.equal(helper.terminated, false);
    lispish.highlight('(g)');
    assert.equal(helper.sent.length, 2);
});

test('a helper that breaks fails what it was asked, and is replaced by the next question', async () => {
    const lispish = runtime();
    const asked = lispish.highlight('(f)');
    const first = worker();
    first.say({ type: 'error', id: first.sent[0].id, message: 'boom' });
    await assert.rejects(asked, /boom/);
    assert.equal(first.terminated, true);
    const again = lispish.highlight('(f)');
    assert.equal(FakeWorker.all.length, 2);
    const second = worker();
    second.onerror({ message: 'gone' });
    await assert.rejects(again, /gone/);
    assert.equal(second.terminated, true);
});

test('the helper being ready does not change the state of the runtime', () => {
    const lispish = runtime();
    const states = [];
    lispish.subscribe(state => states.push(state));
    lispish.highlight('(f)');
    worker().say({ type: 'ready' });
    assert.deepEqual(states, ['idle']);
});

test('the brackets that code is missing are asked of the runtime, and null is for what they cannot mend', async () => {
    const lispish = runtime();
    const asked = lispish.closers('(a (b', 5);
    const { id, method, args } = worker().sent[0];
    assert.deepEqual([method, args], ['Closers', ['(a (b', 5]]);
    worker().say({ type: 'done', id, result: '))' });
    assert.equal(await asked, '))');
});

test('rich output keeps what says what it is, and is cut off whole, counting its bundle', () => {
    const shown = [];
    const output = limitOutput((kind, text, extra) => shown.push([kind, text, extra]), { characters: 100, messages: 100 });
    const bundle = JSON.stringify({ mediaType: 'text/html', bundle: { 'text/html': '<b>x</b>' } });
    output('rich', 'x', bundle);
    assert.deepEqual(shown, [['rich', 'x', bundle]]);
    output('rich', 'y', JSON.stringify({ bundle: { 'text/html': 'z'.repeat(200) } }));
    assert.deepEqual(shown.map(([kind]) => kind), ['rich', 'truncated']);
});
