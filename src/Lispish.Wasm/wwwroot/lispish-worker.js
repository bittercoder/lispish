// Runs the Lispish runtime off the page's thread. See lispish-client.js, which is what talks to it.
//   in:  {id, method, args}, method being one of Lispish.Wasm.Exports; or {cancel: id}, before it has started
//   out: {type: 'ready'} or {type: 'failed', message}, once; then for each request {type: 'started', id},
//        any number of {type: 'output', id, kind, text}, and {type: 'done', id, result} or {type: 'error', id, message}.
//        Output can also follow 'done', from code that was not awaited.
import { limitOutput } from './output-limit.js';

// What this worker is for, which is what it gets ready to do: 'runner' or 'helper'.
const role = self.name;

const loading = load();
loading.then(
    () => postMessage({ type: 'ready' }),
    error => postMessage({ type: 'failed', message: String(error?.message ?? error) }));

// The first time the runtime does each thing it is slow, as it gets to know the code, and so what is first asked of it
// would be slow if it had not been done once already. It is done once the runtime is loaded and before it is asked
// anything, so that whoever types is not the one who waits.
const warm = loading.then(warmUp, () => { });

async function warmUp(lispish) {
    const sample = '(define (square x) (* x x))\n(define-union shape (circle r) (square-of s))\n'
        + '(println (map square (range 5)) "text" 1.5 \\a)\n(let ((xs (list 1 2 3))) (reduce + xs))\n(unknown-name 1';
    try {
        if (role === 'helper') {
            for (const code of [sample, sample.slice(0, 40), '(']) {
                lispish.IsIncomplete(code);
                lispish.Highlight(code);
                lispish.ApplyParinfer?.('smart', code.slice(0, -1), code, code.length, code.length - 1);
                lispish.ParinferIndent?.(code, code.length);
                lispish.Format(code, 60);
                lispish.Complete?.(code, code.length, false);
            }
            lispish.Complete?.('(ma', 3, false);
            lispish.Complete?.('(System.IO.File:Wri', 19, false);
        } else {
            await lispish.RunAsync(sample, 0, () => { });
            await lispish.RunAsync('(+ 1 2)', 0, () => { });
        }
    } catch {
        // Not being warm is only being slow.
    }
}

async function load() {
    const { dotnet } = await import('./_framework/dotnet.js');
    const { getAssemblyExports, getConfig } = await dotnet.create();
    return (await getAssemblyExports(getConfig().mainAssemblyName)).Lispish.Wasm.Exports;
}

// The methods that are given a function for their output.
const runs = new Set(['RunAsync', 'ReplRunAsync']);

const cancelled = new Set();

// Not by setting onmessage: dotnet.js takes a worker that has it set, when dotnet.js is loaded, to be one of its own
// threads, and then never finishes starting.
addEventListener('message', async ({ data: { id, method, args, cancel } }) => {
    if (cancel) {
        cancelled.add(cancel);
        return;
    }

    let lispish;
    try {
        lispish = await loading;
        await warm;
    } catch {
        return; // said already
    }

    if (cancelled.delete(id)) return;

    postMessage({ type: 'started', id });
    try {
        if (runs.has(method)) {
            args = [...args, limitOutput(
                (kind, text, spans) => postMessage({ type: 'output', id, kind, text, spans }))];
        }
        postMessage({ type: 'done', id, result: await lispish[method](...args) });
    } catch (error) {
        postMessage({ type: 'error', id, message: String(error?.message ?? error) });
    }
});
