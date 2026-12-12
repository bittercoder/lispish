// A runnable example: an editor, Run, Stop and Reset, and what the run shows. The page has only
//   <div class="lispish-example"><pre><code>(+ 1 2)</code></pre></div>
// which reads well without scripts, and mountExamples() makes each into an editor. All share one runtime, which is
// not loaded until an example comes near the screen or is used.
import { segments, shiftSpans } from './highlight.js';
import { createRuntime, Stopped } from './lispish-client.js';

let shared;

/** The runtime that examples use unless they are given another. */
export const sharedRuntime = () => shared ??= createRuntime();

export function mountExamples(root = document, runtime = sharedRuntime()) {
    for (const element of root.querySelectorAll('.lispish-example')) mountExample(element, runtime);
}

function create(tag, attributes = {}, ...children) {
    const element = document.createElement(tag);
    for (const [name, value] of Object.entries(attributes)) element.setAttribute(name, value);
    element.append(...children);
    return element;
}

export function mountExample(container, runtime = sharedRuntime()) {
    const original = container.querySelector('code').textContent.replace(/\n$/, '');
    const painted = create('pre', { class: 'lispish-painted', 'aria-hidden': 'true' });
    const input = create('textarea', {
        class: 'lispish-input', 'aria-label': 'Lispish code', spellcheck: 'false', autocomplete: 'off',
        autocapitalize: 'off', autocorrect: 'off', wrap: 'off', rows: '1',
    });
    const runButton = create('button', { type: 'button', class: 'lispish-run', title: 'Ctrl+Enter or Cmd+Enter' }, 'Run');
    const stopButton = create('button', { type: 'button', class: 'lispish-stop' }, 'Stop');
    const resetButton = create('button', { type: 'button', class: 'lispish-reset' }, 'Reset');
    const status = create('span', { class: 'lispish-status', role: 'status' });
    const output = create('pre', { class: 'lispish-output', 'aria-label': 'Output' });

    container.replaceChildren(
        create('div', { class: 'lispish-editor' }, create('div', { class: 'lispish-layers' }, painted, input)),
        create('div', { class: 'lispish-toolbar' }, runButton, stopButton, resetButton, status),
        output);
    container.classList.add('lispish-mounted');

    let state;
    let run = null; // the last run, kept so that what it left running is still heard from
    let running = false;
    let spans = [];
    let text = ''; // what is painted
    let asking = false;
    let visible = false;

    function paint() {
        const parts = segments(text, spans).map(([part, cls]) =>
            cls ? create('span', { class: `lispish-${cls}` }, part) : part);
        // Something after a final newline gives the empty last line its height.
        painted.replaceChildren(...parts, '​');
    }

    function setText(next) {
        spans = shiftSpans(spans, text, next);
        text = next;
        paint();
        highlight();
    }

    // One request at a time, and another if the text has changed meanwhile.
    async function highlight() {
        if (asking || !visible || state === 'failed') return;
        asking = true;
        let asked;
        do {
            asked = text;
            try {
                const answer = await runtime.highlight(asked);
                if (asked === text) {
                    spans = answer;
                    paint();
                }
            } catch (error) {
                if (!(error instanceof Stopped)) break;
                asked = null; // lost with the worker, so ask the new one
            }
        } while (asked !== text);
        asking = false;
    }

    function showStatus(message) {
        status.textContent = running && state === 'loading' ? 'Loading the runtime (about 8 MB)…'
            : running ? 'Running…'
                : message ?? '';
    }

    function setRunning(next, message) {
        running = next;
        runButton.disabled = running;
        stopButton.disabled = !running;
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
        setRunning(true);
        try {
            await mine.done;
            if (run === mine) setRunning(false);
        } catch (error) {
            if (run !== mine) return;
            setRunning(false, error instanceof Stopped ? 'Stopped' : '');
            if (!(error instanceof Stopped)) show('error', `Error: ${error.message}`);
        }
    }

    function reset() {
        const last = run;
        const wasRunning = running;
        run = null;
        if (wasRunning) last.stop();
        else last?.dispose();
        input.value = original;
        setText(original);
        output.replaceChildren();
        setRunning(false);
    }

    runButton.addEventListener('click', start);
    stopButton.addEventListener('click', () => run?.stop());
    resetButton.addEventListener('click', reset);
    input.addEventListener('input', () => setText(input.value));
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
    });

    input.value = original;
    setRunning(false);
    setText(original);

    new IntersectionObserver((entries, observer) => {
        if (!entries.some(entry => entry.isIntersecting)) return;
        observer.disconnect();
        visible = true;
        highlight();
    }, { rootMargin: '200px' }).observe(container);
}
