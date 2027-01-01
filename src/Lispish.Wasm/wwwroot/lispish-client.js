// The page's side of the runtime, which is in a worker so that the page stays usable whatever the code does, and so
// that it can be stopped. One runtime is meant to be shared by everything on a page.

/** Why a run that was stopped did not finish. */
export class Stopped extends Error {
    constructor() {
        super('Stopped');
        this.name = 'Stopped';
    }
}

// The role says what the worker will be asked, so that it can get ready for that: 'runner' runs code, and 'helper' answers
// what the editor asks.
const newWorker = role => new Worker(new URL('./lispish-worker.js', import.meta.url), { type: 'module', name: role });

/** What to say of a runtime while it is not ready, or while something is running in it. */
export const runtimeStatus = (state, running) =>
    state === 'failed' ? 'The runtime could not be loaded. Check your connection and reload the page.'
        : !running ? '' : state === 'loading' ? 'Loading the runtime (about 10 MB)…' : 'Running…';

export function createRuntime({ createWorker = newWorker } = {}) {
    let worker = null;
    let state = 'idle'; // then loading, and ready or failed; crashed if it breaks once ready
    let lastId = 0;
    const requests = new Map(); // id to what was asked, until it is answered
    const listeners = new Map(); // id to what hears a run's output, until the run is disposed of
    const subscribers = new Set();
    let replDefined = false; // whether this worker's REPL has run something, so may know names that no other does

    function setState(next, message) {
        state = next;
        for (const subscriber of subscribers) subscriber(state, message);
    }

    function start() {
        if (worker) return;
        worker = createWorker('runner');
        worker.onmessage = ({ data }) => receive(data);
        worker.onerror = event => {
            if (state !== 'ready') fail(event.message || 'The runtime could not be loaded');
            else fail(`The runtime stopped working${event.message ? `: ${event.message}` : ''}`, 'crashed');
        };
        setState('loading');
    }

    function receive({ type, id, kind, text, spans, result, message }) {
        const request = requests.get(id);
        switch (type) {
            case 'ready':
                setState('ready');
                break;
            case 'failed':
                fail(message);
                break;
            case 'started':
                if (request) request.started = true;
                break;
            case 'output':
                listeners.get(id)?.(kind, text, spans ? JSON.parse(spans) : undefined);
                break;
            case 'done':
                requests.delete(id);
                if (request?.method === 'ReplRunAsync') replDefined = true;
                request?.resolve(result);
                break;
            case 'error': // the runtime itself threw, so it is not to be trusted with more
                requests.delete(id);
                request?.reject(new Error(message));
                if (!request?.editor) restart(); // a question from the editor is not worth what has been defined
                break;
        }
    }

    function discard() {
        worker?.terminate();
        if (worker) worker.onmessage = worker.onerror = null;
        worker = null;
        replDefined = false;
        listeners.forEach((_, id) => { if (!requests.has(id)) listeners.delete(id); });
    }

    // The next thing that needs the runtime starts another.
    function fail(message, next = 'failed') {
        discard();
        const waiting = [...requests.values()];
        requests.clear();
        listeners.clear();
        setState(next, message);
        for (const request of waiting) request.reject(new Error(message));
    }

    // A new worker, which is sent what the old one had not started on. What it had started is lost.
    function restart() {
        discard();
        const lost = [];
        const unstarted = [];
        for (const [id, request] of requests) (request.started ? lost : unstarted).push([id, request]);
        for (const [id, request] of lost) {
            requests.delete(id);
            listeners.delete(id);
            request.reject(new Stopped());
        }
        start();
        for (const [id, { method, args }] of unstarted) worker.postMessage({ id, method, args });
    }

    function request(id, method, args, editor = false) {
        start();
        return new Promise((resolve, reject) => {
            requests.set(id, { method, args, editor, resolve, reject, started: false });
            worker.postMessage({ id, method, args });
        });
    }

    const call = (method, ...args) => request(++lastId, method, args);

    // What the editor asks while someone types is answered by a worker of its own, so that it is not kept waiting by
    // code that is running, and is not lost when that is stopped. It is started by the first question, and replaced by
    // the next if it breaks.
    let helper = null;
    const helping = new Map(); // id to what was asked of the helper, until it is answered

    function dismissHelper(message) {
        helper?.terminate();
        if (helper) helper.onmessage = helper.onerror = null;
        helper = null;
        const waiting = [...helping.values()];
        helping.clear();
        for (const { reject } of waiting) reject(new Error(message));
    }

    function help(method, ...args) {
        if (!helper) {
            helper = createWorker('helper');
            helper.onmessage = ({ data: { type, id, result, message } }) => {
                const asked = helping.get(id);
                if (type === 'failed') dismissHelper(message);
                else if (type === 'done' || type === 'error') {
                    helping.delete(id);
                    if (type === 'done') asked?.resolve(result);
                    else {
                        asked?.reject(new Error(message));
                        dismissHelper(message);
                    }
                }
            };
            helper.onerror = event => dismissHelper(event.message || 'The runtime could not be loaded');
        }
        return new Promise((resolve, reject) => {
            const id = ++lastId;
            helping.set(id, { resolve, reject });
            helper.postMessage({ id, method, args });
        });
    }

    // What depends on what the REPL has defined is known only to the worker that ran it, which is asked when it is idle.
    const helpWithNames = (method, ...args) =>
        replDefined && [...requests.values()].every(asked => asked.editor)
            ? request(++lastId, method, args, true) : help(method, ...args);

    function execute(method, args, onOutput) {
        const id = ++lastId;
        listeners.set(id, onOutput);
        return {
            /** Settles when the run ends. Output can still arrive afterwards, from code that was not awaited. */
            done: request(id, method, args),
            /** Ends this run and whatever else the runtime is doing, by replacing the worker. */
            stop() {
                const asked = requests.get(id);
                requests.delete(id);
                listeners.delete(id);
                asked?.reject(new Stopped());
                // While it loads there is nothing to interrupt, and replacing the worker would begin the loading again.
                if (state === 'loading') worker.postMessage({ cancel: id });
                else if (worker) restart();
            },
            /** Stops listening. */
            dispose() {
                listeners.delete(id);
            },
        };
    }

    return {
        /** Begins loading the runtime, if that has not begun. Anything that needs it does this too. */
        start,
        /**
         * Tells the function the state now, and each time it changes, with why if it has failed or crashed. Returns a
         * function that ends that.
         */
        subscribe(subscriber) {
            subscribers.add(subscriber);
            subscriber(state);
            return () => subscribers.delete(subscriber);
        },
        /** Runs an example on its own. */
        run: (source, onOutput, steps = 0) => execute('RunAsync', [source, steps], onOutput),
        replRun: (source, onOutput) => execute('ReplRunAsync', [source], onOutput),
        /**
         * Runs a program on its own and records it, step by step. Gives a run as run does, whose done resolves to
         * {steps, output, flow, truncated}.
         */
        record(source, watches = []) {
            const run = execute('RecordAsync', [source, JSON.stringify(watches)], () => { });
            const done = run.done.then(recording => {
                const parsed = JSON.parse(recording);
                for (const shown of parsed.output) shown.spans = shown.spans ? JSON.parse(shown.spans) : undefined;
                return parsed;
            });
            return { done, stop: run.stop, dispose: run.dispose };
        },
        replReset: () => call('ReplReset'),
        replModuleName: () => call('ReplModuleName'),
        isIncomplete: source => help('IsIncomplete', source),
        format: (source, width) => help('Format', source, width),
        /** The closing brackets to type at the cursor to finish what is open there, or null if something else is missing. */
        closers: (source, cursor) => help('Closers', source, cursor),
        /** What could be typed at the cursor: {start, items}, the items taking the place of the text from start. */
        complete: async (source, cursor, all = false) => JSON.parse(await helpWithNames('Complete', source, cursor, all)),
        /** How the calls around the cursor are written, innermost first: [{label, parameters, active, hint, name, start}]. */
        signatures: async (source, cursor) => JSON.parse(await helpWithNames('Signatures', source, cursor)),
        /** All that is written of a name that completion offered, or an empty string if nothing is known of it. */
        documentation: async (name, source, cursor) => {
            const written = await helpWithNames('Documentation', name, source, cursor);
            return written ? JSON.parse(written) : null;
        },
        /**
         * What Parinfer makes of the text, as {text, cursor, success}. The mode is 'indent', 'paren' or 'smart'; smart is
         * given the text as it was before the edit, and where the cursor was in it, to know what the edit was.
         */
        parinfer: async (mode, previous, source, cursor, previousCursor = -1) =>
            JSON.parse(await help('ApplyParinfer', mode, previous, source, cursor, previousCursor)),
        /** The indentation for a new line at the cursor. */
        parinferIndent: (source, cursor) => help('ParinferIndent', source, cursor),
        highlight: async source => JSON.parse(await help('Highlight', source)),
        /** What is wrong with a program: [{start, length, severity, message, fixes: [{title, source}]}]. */
        check: async source => JSON.parse(await help('Check', source)),
        /** What the name at an offset is, as {start, length, markdown}, or null. */
        hover: async (source, offset) => {
            const shown = await help('Hover', source, offset);
            return shown ? JSON.parse(shown) : null;
        },
    };
}
