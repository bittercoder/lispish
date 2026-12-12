// The REPL: what the terminal's does, in a page. The page has only
//   <div class="lispish-repl"><p>The REPL needs JavaScript.</p></div>
// and mountRepls() fills it. A REPL has a runtime, and so a worker, to itself: what is defined is kept there, and
// Stop can only end what runs by ending the worker.
import { createRuntime, Stopped } from './lispish-client.js';
import { coloured, create, createEditor } from './lispish-editor.js';
import { createHistory, historyStep, overflow, prompt } from './repl-logic.js';

const limits = { entries: 2000, characters: 200_000 };

export function mountRepls(root = document) {
    for (const element of root.querySelectorAll('.lispish-repl')) mountRepl(element);
}

export function mountRepl(container, runtime = createRuntime()) {
    const editor = createEditor(runtime, 'Lispish input');
    const { input } = editor;
    const promptText = create('span', { class: 'lispish-prompt' });
    const log = create('div', { class: 'lispish-log', role: 'log', 'aria-label': 'REPL output', tabindex: '0' });
    const button = (label, title) => create('button', { type: 'button', title }, label);
    const evaluateButton = button('Evaluate', 'Ctrl+Enter or Cmd+Enter');
    const newLineButton = button('New line', 'Shift+Enter');
    const stopButton = button('Stop', 'Ends what is running. What has been defined is lost.');
    const resetButton = button('Reset', 'Start again, with nothing defined');
    const status = create('span', { class: 'lispish-status', role: 'status' });

    container.replaceChildren(
        log,
        create('div', { class: 'lispish-entry' }, promptText, editor.element),
        create('div', { class: 'lispish-toolbar' }, evaluateButton, newLineButton, stopButton, resetButton, status));

    const history = createHistory();
    let state;
    let module = null;
    let run = null; // the last run, kept so that what it left running is heard from, and can be stopped
    let generation = 0; // goes up when the session is replaced, so that nothing more of the old one is shown
    let running = false;
    let deciding = false; // whether Enter is waiting to hear if the input is complete
    let stoppable = false;

    function update() {
        promptText.textContent = prompt(module);
        evaluateButton.disabled = newLineButton.disabled = running || deciding;
        stopButton.disabled = !(running || deciding || stoppable);
        status.textContent = state === 'loading' ? 'Loading the runtime (about 8 MB)…'
            : state === 'failed' ? 'The runtime could not be loaded. Reload the page to try again.'
                : running ? 'Running…' : '';
    }

    // Keeps the end in view, unless the reader has scrolled back from it.
    function append(change) {
        const atEnd = log.scrollHeight - log.scrollTop - log.clientHeight < 8;
        change();
        const drop = overflow([...log.children].map(child => child.textContent.length), limits);
        for (let i = 0; i < drop; i++) log.firstChild.remove();
        if (atEnd) log.scrollTop = log.scrollHeight;
    }

    const note = text => append(() => log.append(create('div', { class: 'lispish-note' }, text)));

    function show(kind, shown) {
        if (kind === 'clear') {
            log.replaceChildren();
            return;
        }

        append(() => {
            const last = log.lastElementChild;
            const printed = last?.classList.contains('lispish-printed') ? last : null;
            if (kind === 'printed' && printed && printed.textContent.length < 4000) {
                printed.firstChild.appendData(shown);
                return;
            }

            // Printed text comes in pieces, which are not lines: anything else starts a line of its own.
            const unended = printed && !printed.textContent.endsWith('\n');
            if (kind === 'printed') log.append(create('span', { class: 'lispish-printed' }, shown));
            else {
                if (unended) printed.firstChild.appendData('\n');
                log.append(create('span', { class: `lispish-${kind}` }, shown + '\n'));
            }
        });
    }

    function echo(source) {
        const code = create('code', {}, source);
        append(() => log.append(create('div', { class: 'lispish-echo' },
            create('span', { class: 'lispish-prompt' }, prompt(module)), code)));
        // Asked before the run is, so answered before it.
        runtime.highlight(source).then(spans => code.replaceChildren(...coloured(source, spans)), () => { });
        log.scrollTop = log.scrollHeight;
    }

    async function evaluate(source = input.value) {
        if (running || deciding || !source.trim()) return;
        history.add(source);
        echo(source);
        editor.set('');
        if (['(exit)', '(quit)'].includes(source.trim())) {
            note('There is nothing to leave here. Reset starts again.');
            return;
        }

        const previous = run;
        const mine = generation;
        running = stoppable = true;
        const current = run = runtime.replRun(source, (kind, shown) => { if (generation === mine) show(kind, shown); });
        update();
        try {
            await current.done;
            // What was left running is now heard from through this run, and all sent before it has arrived.
            previous?.dispose();
            const name = await runtime.replModuleName();
            if (generation !== mine) return;
            module = name ?? null;
        } catch (error) {
            if (generation !== mine) return;
            if (!(error instanceof Stopped)) {
                // The worker has been replaced, or could not be started.
                generation++;
                module = null;
                stoppable = false;
                show('error', `Error: ${error.message}`);
                note('The session was lost: what you had defined is gone.');
            }
        }
        running = false;
        update();
    }

    function newLine() {
        input.setRangeText('\n', input.selectionStart, input.selectionEnd, 'end');
        editor.sync();
        input.focus();
        input.scrollIntoView({ block: 'nearest' });
    }

    // Evaluates what is complete, and otherwise goes on to another line.
    async function enter() {
        if (running || deciding || !input.value.trim()) return;
        const source = input.value;
        const mine = generation;
        deciding = input.readOnly = true; // so that what is asked about is what is there when the answer comes
        update();
        let incomplete = null;
        try {
            incomplete = await runtime.isIncomplete(source);
        } catch (error) {
            if (!(error instanceof Stopped)) show('error', `Error: ${error.message}`);
        }
        deciding = input.readOnly = false;
        update();
        if (incomplete === null || generation !== mine) return;
        if (incomplete) newLine();
        else evaluate(source);
    }

    // Ends the session by ending its worker, unless that is only still loading, when there is no session yet.
    function stop() {
        const loading = state === 'loading';
        generation++;
        running = false;
        if (run) run.stop();
        if (loading) note('Stopped before it ran.');
        else {
            module = null;
            stoppable = false;
            note('Stopped. The session was lost: what you had defined is gone.');
        }
        update();
    }

    function reset() {
        if (running) stop();
        else {
            generation++;
            module = null;
            if (run) runtime.replReset().catch(() => { });
        }
        log.replaceChildren();
        note('A new session, with nothing defined.');
        update();
        input.focus();
    }

    function recall(direction) {
        const entry = history[direction](input.value);
        if (entry === null) return false;
        editor.set(entry);
        input.setSelectionRange(entry.length, entry.length);
        input.scrollIntoView({ block: 'nearest' });
        return true;
    }

    input.addEventListener('keydown', event => {
        if (event.isComposing) return;
        const modified = event.ctrlKey || event.metaKey;
        if (event.key === 'Enter') {
            if (event.shiftKey && !modified) return; // a new line, as in any textarea
            event.preventDefault();
            if (modified) evaluate();
            else enter();
        } else if (!modified && !event.shiftKey && !event.altKey && !input.readOnly) {
            const direction = historyStep(event.key, input.value, input.selectionStart, input.selectionEnd);
            if (direction && recall(direction)) event.preventDefault();
        }
    });
    evaluateButton.addEventListener('click', () => { evaluate(); input.focus(); });
    newLineButton.addEventListener('click', newLine);
    stopButton.addEventListener('click', () => { stop(); input.focus(); });
    resetButton.addEventListener('click', reset);

    runtime.subscribe(next => {
        state = next;
        update();
    });

    note('Lispish. Enter evaluates what is complete; Shift+Enter starts a new line; Up and Down recall earlier input.');
    editor.show();
    runtime.start();
    input.focus();
}
