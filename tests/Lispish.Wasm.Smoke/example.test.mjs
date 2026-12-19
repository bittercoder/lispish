// When an example runs, and when it offers to stop, with a fake worker and fake time.
import assert from 'node:assert/strict';
import { beforeEach, mock, test } from 'node:test';
import { createRuntime } from '../../src/Lispish.Wasm/wwwroot/lispish-client.js';
import { createExampleRunner } from '../../src/Lispish.Wasm/wwwroot/example-runner.js';

class FakeWorker {
    static all = [];
    sent = [];
    terminated = false;
    constructor() { FakeWorker.all.push(this); }
    postMessage(message) { this.sent.push(message); }
    terminate() { this.terminated = true; }
    say(data) { this.onmessage({ data }); }
}
const worker = () => FakeWorker.all.at(-1);
const settle = () => new Promise(resolve => setImmediate(resolve));

let source, view, runner, clock;

beforeEach(() => {
    mock.timers.reset();
    mock.timers.enable({ apis: ['setTimeout'] });
    FakeWorker.all = [];
    source = '(f)';
    clock = 0;
    view = { status: '', stop: false, output: [] };
    runner = createExampleRunner(createRuntime({ createWorker: () => new FakeWorker() }), {
        source: () => source,
        status: text => view.status = text,
        stoppable: shown => view.stop = shown,
        clear: () => view.output = [],
        show: (kind, text) => view.output.push([kind, text]),
    }, { now: () => clock, pause: 500, steps: 1234 });
});

/** The worker that was last asked for the method: the code is run in one, and the editor's questions go to another. */
const workerFor = method => FakeWorker.all.findLast(w => w.sent.some(m => m.method === method));
/** The last request made of a worker for the method. */
const asked = method => workerFor(method).sent.findLast(m => m.method === method);
async function answer(method, result) {
    const { id } = asked(method);
    workerFor(method).say({ type: 'started', id });
    workerFor(method).say({ type: 'done', id, result });
    await settle();
}
async function edit(text) {
    source = text;
    runner.edited();
    mock.timers.tick(500);
    await settle();
}

test('typing runs the code once it pauses, not at each key', async () => {
    source = '(f 1)';
    runner.edited();
    mock.timers.tick(400);
    source = '(f 12)';
    runner.edited();
    mock.timers.tick(400);
    assert.equal(FakeWorker.all.length, 0);
    mock.timers.tick(100);
    await settle();
    await answer('IsIncomplete', false);
    assert.deepEqual(asked('RunAsync').args, ['(f 12)', 1234]);
});

test('code that was typed is run with a limit on its steps, and code that was asked for is not', async () => {
    runner.run();
    assert.deepEqual(asked('RunAsync').args, ['(f)', 0]);
    worker().say({ type: 'ready' });
    await answer('RunAsync');
    await edit('(g)');
    await answer('IsIncomplete', false);
    assert.deepEqual(asked('RunAsync').args, ['(g)', 1234]);
    await answer('RunAsync');
    source = '(h)';
    runner.run(); // Ctrl+Enter
    assert.deepEqual(asked('RunAsync').args, ['(h)', 0]);
});

test('an example that appears is run without a limit', () => {
    runner.appeared();
    assert.deepEqual(asked('RunAsync').args, ['(f)', 0]);
});

test('code that is not finished is not run, and what was shown stays', async () => {
    runner.run();
    worker().say({ type: 'ready' });
    worker().say({ type: 'output', id: asked('RunAsync').id, kind: 'value', text: '1' });
    await answer('RunAsync');
    await edit('(f');
    await answer('IsIncomplete', true);
    assert.equal(workerFor('RunAsync').sent.filter(m => m.method === 'RunAsync').length, 1);
    assert.equal(view.status, 'Unfinished: Ctrl+] closes it');
    assert.deepEqual(view.output, [['value', '1']]);
});

test('what was shown is replaced only when the new run has something to show', async () => {
    runner.run();
    worker().say({ type: 'output', id: asked('RunAsync').id, kind: 'value', text: '1' });
    await answer('RunAsync');
    await edit('(g)');
    await answer('IsIncomplete', false);
    assert.deepEqual(view.output, [['value', '1']]);
    workerFor('RunAsync').say({ type: 'output', id: asked('RunAsync').id, kind: 'error', text: 'Error: no g' });
    assert.deepEqual(view.output, [['value', '1']]);
    await answer('RunAsync');
    assert.deepEqual(view.output, [['error', 'Error: no g']]);
    await edit('(def x 1)');
    await answer('IsIncomplete', false);
    await answer('RunAsync');
    assert.deepEqual(view.output, []);
});

test('stop is offered only for a run that goes on for two seconds', async () => {
    runner.run();
    worker().say({ type: 'ready' });
    mock.timers.tick(1999);
    assert.equal(view.stop, false);
    mock.timers.tick(1);
    assert.equal(view.stop, true);
    await answer('RunAsync');
    assert.equal(view.stop, false);
    runner.run();
    mock.timers.tick(1000);
    await answer('RunAsync');
    mock.timers.tick(5000);
    assert.equal(view.stop, false);
});

test('after stop the code can be run again, in a new worker', async () => {
    runner.run();
    worker().say({ type: 'ready' });
    worker().say({ type: 'started', id: asked('RunAsync').id });
    const first = worker();
    mock.timers.tick(2000);
    runner.stop();
    await settle();
    assert.equal(first.terminated, true);
    assert.equal(view.status, 'Stopped');
    assert.equal(view.stop, false);
    runner.run();
    assert.notEqual(worker(), first);
    await answer('RunAsync');
    assert.equal(view.status, '');
});

/** A run that has started and is not done. */
function running() {
    runner.run();
    worker().say({ type: 'ready' });
    worker().say({ type: 'started', id: asked('RunAsync').id });
    return worker();
}

test('an edit while a run is going waits for it, and then runs the new code', async () => {
    const first = running();
    await edit('(g)');
    await answer('IsIncomplete', false);
    assert.equal(first.terminated, false);
    assert.equal(first.sent.filter(m => m.method === 'RunAsync').length, 1);
    await answer('RunAsync');
    await answer('IsIncomplete', false);
    assert.deepEqual(asked('RunAsync').args, ['(g)', 1234]);
    assert.equal(first.terminated, false);
});

test('of several edits while a run is going, only the last is run', async () => {
    running();
    await edit('(g)');
    await answer('IsIncomplete', false);
    await edit('(h)');
    await answer('IsIncomplete', false);
    await answer('RunAsync');
    await answer('IsIncomplete', false);
    const runs = FakeWorker.all.flatMap(w => w.sent).filter(m => m.method === 'RunAsync').map(m => m.args[0]);
    assert.deepEqual(runs, ['(f)', '(h)']);
});

test('an edit ends a run that has gone on for a second, and runs the new code', async () => {
    const first = running();
    await edit('(g)');
    await answer('IsIncomplete', false);
    mock.timers.tick(999);
    assert.equal(first.terminated, false);
    mock.timers.tick(1);
    await settle();
    assert.equal(first.terminated, true);
    await answer('IsIncomplete', false);
    assert.deepEqual(asked('RunAsync').args, ['(g)', 1234]);
    assert.notEqual(workerFor('RunAsync'), first);
});

test('an edit that leaves the code unfinished does not disturb a run that is going', async () => {
    const first = running();
    await edit('(g');
    await answer('IsIncomplete', true);
    mock.timers.tick(5000);
    assert.equal(first.terminated, false);
    assert.notEqual(view.status, 'Unfinished: Ctrl+] closes it');
});

test('an edit that is undone while a run is going does not end it', async () => {
    const first = running();
    await edit('(g)');
    await answer('IsIncomplete', false);
    source = '(f)';
    runner.edited();
    mock.timers.tick(5000);
    await settle();
    assert.equal(first.terminated, false);
});

test('the editor is not held up by a run that is going', async () => {
    running();
    await edit('(g)');
    assert.ok(workerFor('IsIncomplete') !== workerFor('RunAsync'));
});

test('stop can end what an earlier run left going, when it holds up the next', async () => {
    runner.run();
    worker().say({ type: 'ready' });
    await answer('RunAsync');
    const first = worker();
    await edit('(g)');
    await answer('IsIncomplete', false); // the run is never answered: the worker is busy
    mock.timers.tick(2000);
    assert.equal(view.stop, true);
    runner.stop();
    await settle();
    assert.equal(first.terminated, true);
    assert.equal(view.status, 'Stopped');
});

test('an example runs when it first appears, unless something has been done with it already', async () => {
    runner.appeared();
    runner.appeared();
    assert.equal(worker().sent.length, 1);
    assert.deepEqual(asked('RunAsync').args, ['(f)', 0]);
});

test('appearing does not run over an edit that is waiting to run', async () => {
    source = '(g';
    runner.edited();
    runner.appeared();
    assert.equal(FakeWorker.all.length, 0);
});

test('reset runs the original again, and forgets an edit that has not yet run', async () => {
    source = '(g)';
    runner.edited();
    source = '(f)'; // the page puts the original back
    runner.reset();
    mock.timers.tick(1000);
    await settle();
    assert.deepEqual(worker().sent.map(m => m.args[0]), ['(f)']);
});

test('the time the runtime takes to load does not count towards offering stop', () => {
    runner.appeared();
    mock.timers.tick(10_000);
    assert.equal(view.stop, false);
    assert.match(view.status, /Loading/);
    worker().say({ type: 'ready' });
    mock.timers.tick(2000);
    assert.equal(view.stop, true);
});

test('a runtime that cannot be loaded is said, with what to do, and Run tries again', async () => {
    runner.run();
    worker().onerror({});
    await settle();
    assert.match(view.output.map(([, text]) => text).join('\n'), /could not be loaded.*reload the page/is);
    runner.run();
    assert.equal(FakeWorker.all.length, 2);
});

test('what was shown stays whole until the run has all of what replaces it', async () => {
    view.output = [['value', 'built']];
    runner.run();
    worker().say({ type: 'ready' });
    const { id } = asked('RunAsync');
    worker().say({ type: 'output', id, kind: 'printed', text: 'a' });
    worker().say({ type: 'output', id, kind: 'value', text: '1' });
    assert.deepEqual(view.output, [['value', 'built']]);

    await answer('RunAsync');
    assert.deepEqual(view.output, [['printed', 'a'], ['value', '1']]);
});

test('a run that takes a while shows its output as it comes', async () => {
    view.output = [['value', 'built']];
    runner.run();
    worker().say({ type: 'ready' });
    const { id } = asked('RunAsync');
    worker().say({ type: 'output', id, kind: 'printed', text: 'a' });
    mock.timers.tick(2000);
    worker().say({ type: 'output', id, kind: 'printed', text: 'b' });

    assert.deepEqual(view.output, [['printed', 'a'], ['printed', 'b']]);
});

test('a run says how long it took, once it is done', async () => {
    runner.run();
    worker().say({ type: 'ready' });
    clock = 1000;
    await answer('RunAsync');
    assert.equal(view.status, 'Ran in 1000 ms');
});

test('the time the runtime takes to load is not the time the run took', async () => {
    runner.run();
    clock = 5000;
    worker().say({ type: 'ready' });
    clock = 5042;
    await answer('RunAsync');
    assert.equal(view.status, 'Ran in 42 ms');
});

test('a run that was not asked for says nothing of its time', async () => {
    runner.appeared();
    worker().say({ type: 'ready' });
    clock = 7;
    await answer('RunAsync');
    assert.equal(view.status, '');
});

test('a run that is stopped does not say how long it took', async () => {
    runner.run();
    worker().say({ type: 'ready' });
    runner.stop();
    assert.equal(view.status, 'Stopped');
});
