// Runs the Lispish runtime off the page's thread. See lispish-client.js, which is what talks to it.
//   in:  {id, method, args}, method being one of Lispish.Wasm.Exports; or {cancel: id}, before it has started
//   out: {type: 'ready'} or {type: 'failed', message}, once; then for each request {type: 'started', id},
//        any number of {type: 'output', id, kind, text}, and {type: 'done', id, result} or {type: 'error', id, message}.
//        Output can also follow 'done', from code that was not awaited.
import { limitOutput } from './output-limit.js';

const loading = load();
loading.then(
    () => postMessage({ type: 'ready' }),
    error => postMessage({ type: 'failed', message: String(error?.message ?? error) }));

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
