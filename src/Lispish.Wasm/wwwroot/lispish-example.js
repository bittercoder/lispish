// A runnable example: an editor, Run, Stop and Reset, and what the run shows. The page has only
//   <div class="lispish-example"><pre><code>(+ 1 2)</code></pre></div>
// which reads well without scripts, and mountExamples() makes each into an editor. All share one runtime, which is
// not loaded until an example comes near the screen or is used.
import { createRuntime, Stopped } from './lispish-client.js';
import { create, createEditor } from './lispish-editor.js';

let shared;

/** The runtime that examples use unless they are given another. */
export const sharedRuntime = () => shared ??= createRuntime();

export function mountExamples(root = document, runtime = sharedRuntime()) {
    for (const element of root.querySelectorAll('.lispish-example')) mountExample(element, runtime);
}

export function mountExample(container, runtime = sharedRuntime()) {
    const original = container.querySelector('code').textContent.replace(/\n$/, '');
    const editor = createEditor(runtime, 'Lispish code');
    const { input } = editor;
    const runButton = create('button', { type: 'button', class: 'lispish-run', title: 'Ctrl+Enter or Cmd+Enter' }, 'Run');
    const stopButton = create('button', { type: 'button', class: 'lispish-stop' }, 'Stop');
    const resetButton = create('button', { type: 'button', class: 'lispish-reset' }, 'Reset');
    const status = create('span', { class: 'lispish-status', role: 'status' });
    const output = create('pre', { class: 'lispish-output', 'aria-label': 'Output' });

    container.replaceChildren(
        editor.element,
        create('div', { class: 'lispish-toolbar' }, runButton, stopButton, resetButton, status),
        output);
    container.classList.add('lispish-mounted');

    let state;
    let run = null; // the last run, kept so that what it left running is still heard from
    let running = false;
    // Whether Stop has anything to end. There is no telling when a run is over that nothing of it is still going on
    // (what was not awaited can loop or print for ever), so this stays so until the runtime is replaced.
    let stoppable = false;

    function showStatus(message) {
        status.textContent = running && state === 'loading' ? 'Loading the runtime (about 8 MB)…'
            : running ? 'Running…'
                : message ?? '';
    }

    function setRunning(next, message) {
        running = next;
        runButton.disabled = running;
        stopButton.disabled = !(running || stoppable);
        showStatus(message);
    }

    function show(kind, shown) {
        if (kind === 'clear') {
            output.replaceChildren();
        } else if (kind === 'printed') {
            // Printed text comes in pieces, which are not lines.
            const last = output.lastChild;
            if (last?.className === 'lispish-printed') last.firstChild.appendData(shown);
            else output.append(create('span', { class: 'lispish-printed' }, shown));
        } else {
            const printed = output.lastChild?.className === 'lispish-printed' && output.lastChild.textContent;
            if (printed && !printed.endsWith('\n')) output.append('\n');
            output.append(create('span', { class: `lispish-${kind}` }, shown + '\n'));
        }
    }

    async function start() {
        if (running) return;
        run?.dispose();
        output.replaceChildren();
        const mine = run = runtime.run(input.value, (kind, shown) => { if (run === mine) show(kind, shown); });
        stoppable = true;
        setRunning(true);
        try {
            await mine.done;
            if (run === mine) setRunning(false);
        } catch (error) {
            if (run !== mine) return;
            stoppable = false;
            setRunning(false, error instanceof Stopped ? 'Stopped' : '');
            if (!(error instanceof Stopped)) show('error', `Error: ${error.message}`);
        }
    }

    function reset() {
        // A run that has returned is kept, unheard, so that Stop can still end what it left going.
        if (running) {
            const last = run;
            run = null;
            stoppable = false;
            last.stop();
        } else run?.dispose();
        editor.set(original);
        output.replaceChildren();
        setRunning(false);
    }

    runButton.addEventListener('click', start);
    // A run that is going on says that it was stopped by failing. One that has returned cannot, so it is said here.
    function stop() {
        const returned = !running;
        run?.stop();
        if (!returned) return;
        stoppable = false;
        setRunning(false, 'Stopped');
    }

    stopButton.addEventListener('click', stop);
    resetButton.addEventListener('click', reset);
    input.addEventListener('focus', () => runtime.start());
    input.addEventListener('keydown', event => {
        if (event.key === 'Enter' && (event.ctrlKey || event.metaKey)) {
            event.preventDefault();
            start();
        }
    });

    runtime.subscribe(next => {
        state = next;
        if (running) showStatus();
        // The runtime has gone or is being replaced, so nothing is left of what ran in the old one.
        else if ((next === 'loading' || next === 'crashed') && stoppable) {
            stoppable = false;
            setRunning(false);
        }
    });

    setRunning(false);
    editor.set(original);

    new IntersectionObserver((entries, observer) => {
        if (!entries.some(entry => entry.isIntersecting)) return;
        observer.disconnect();
        editor.show();
    }, { rootMargin: '200px' }).observe(container);
}
