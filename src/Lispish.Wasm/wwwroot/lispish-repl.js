// The REPL: what the terminal's does, in a page. The page has only
//   <div class="lispish-repl"><p>The REPL needs JavaScript.</p></div>
// and mountRepls() fills it. A REPL has a runtime, and so a worker, to itself: what is defined is kept there, and
// Stop can only end what runs by ending the worker.
import { createRuntime, Stopped } from './lispish-client.js';
import { coloured, create, createEditor, outputLine, parinferOn, setParinfer } from './lispish-editor.js';
import { followTheme, registerDefaults, showRich } from './lispish-visuals.js';
import { createSlowness } from './slow.js';
import { atEndOfInput, createHistory, historyStep, overflow, prompt, typedAfter } from './repl-logic.js';

registerDefaults();

const limits = { entries: 2000, characters: 200_000 };

export function mountRepls(root = document) {
    followTheme(root);
    for (const element of root.querySelectorAll('.lispish-repl')) mountRepl(element);
}

export function mountRepl(container, runtime = createRuntime()) {
    const editor = createEditor(runtime, 'Lispish input', { indentOnEnter: false });
    const { input } = editor;
    const promptText = create('span', { class: 'lispish-prompt' });
    const log = create('div', { class: 'lispish-log', role: 'log', 'aria-label': 'REPL output', tabindex: '0' });
    const button = (label, title) => create('button', { type: 'button', title }, label);
    const evaluateButton = button('Evaluate', 'Ctrl+Enter or Cmd+Enter');
    const newLineButton = button('New line', 'Shift+Enter');
    const formatButton = button('Format', 'Lays the input out');
    const stopButton = button('Stop', 'Ends what is running. What has been defined is lost.');
    const resetButton = button('Reset', 'Start again, with nothing defined');
    const parinferBox = create('input', { type: 'checkbox' });
    parinferBox.checked = parinferOn();
    const parinferLabel = create('label', {
        class: 'lispish-parinfer',
        title: 'Closing brackets are put in from how the code is indented, as Parinfer does',
    }, parinferBox, ' Parinfer');
    const status = create('span', { class: 'lispish-status', role: 'status' });
    stopButton.hidden = true;
    const offerStop = createSlowness(shown => stopButton.hidden = !shown);

    container.replaceChildren(
        log,
        create('div', { class: 'lispish-entry' }, promptText, editor.element),
        create('div', { class: 'lispish-toolbar' }, evaluateButton, newLineButton, formatButton, stopButton, resetButton, parinferLabel, status));

    const history = createHistory();
    let state;
    let module = null;
    let run = null; // the last run, kept so that what it left running is heard from, and can be stopped
    let generation = 0; // goes up when the session is replaced, so that nothing more of the old one is shown
    let running = false;
    let deciding = false; // whether Enter is waiting to hear if the input is complete

    function update() {
        promptText.textContent = prompt(module);
        evaluateButton.disabled = running || deciding;
        offerStop(running || deciding);
        status.textContent = state === 'loading' ? 'Loading the runtime (about 10 MB)…'
            : state === 'failed' ? 'The runtime could not be loaded. Check your connection and reload the page.'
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

    function show(kind, shown, spans) {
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
                if (kind === 'rich') showRich(log, spans, shown, () => outputLine(kind, shown, spans));
                else log.append(outputLine(kind, shown, spans, amend));
            }
        });
    }

    // A fix is put in the input, to be looked over and evaluated, not run.
    function amend(source) {
        editor.set(source);
        input.setSelectionRange(source.length, source.length);
        input.focus();
        input.scrollIntoView({ block: 'nearest' });
    }

    function echo(source) {
        const code = create('code', {}, source);
        append(() => log.append(create('div', { class: 'lispish-echo' },
            create('span', { class: 'lispish-prompt' }, prompt(module)), code)));
        // Asked before the run is, so answered before it.
        runtime.highlight(source).then(spans => code.replaceChildren(...coloured(source, spans)), () => { });
        log.scrollTop = log.scrollHeight;
    }

    // What is left in the input afterwards is what was typed while finding out that the source was complete.
    async function evaluate(source = input.value, rest = '') {
        if (running || deciding || !source.trim()) return;
        editor.closeMenu();
        source = source.trimEnd(); // of the new lines that typing ahead leaves behind
        history.add(source);
        echo(source);
        const cursor = Math.max(0, input.selectionStart - (input.value.length - rest.length));
        editor.set(rest);
        input.setSelectionRange(cursor, cursor);
        if (['(exit)', '(quit)'].includes(source.trim())) {
            note('There is nothing to leave here. Reset starts again.');
            return;
        }

        const previous = run;
        const mine = generation;
        running = true;
        const current = run = runtime.replRun(source, (kind, shown, spans) => { if (generation === mine) show(kind, shown, spans); });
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
                show('error', `Error: ${error.message}`);
                note('The session was lost: what you had defined is gone.');
            }
        }
        running = false;
        update();
    }

    async function newLine() {
        await editor.newLine();
        input.focus();
        input.scrollIntoView({ block: 'nearest' });
    }

    // Evaluates what is complete, and otherwise goes on to another line. The key itself makes the new line, so that
    // nothing typed while the runtime is asked is lost, and the line is taken away again if the input was complete.
    async function enter(event) {
        if (running || deciding) return;
        // With Parinfer, the brackets are always there, so the input is always complete: what is typed at the end is
        // evaluated, and what is typed in the middle of the code goes on a line of its own. The key is not left to
        // make the new line, as the brackets would be put back after it.
        const inferred = parinferOn();
        if (inferred) {
            event.preventDefault();
            await editor.settled(); // so that what was just typed has its brackets
            if (running || deciding) return;
        }

        const source = input.value;
        if (!source.trim()) {
            event.preventDefault();
            return;
        }

        if (inferred) {
            if (!atEndOfInput(source, input.selectionEnd)) return newLine();
        } else input.setSelectionRange(input.selectionEnd, input.selectionEnd); // so that the new line replaces nothing

        const at = input.selectionEnd;
        const mine = generation;
        deciding = true;
        update();
        let incomplete = null;
        try {
            incomplete = await runtime.replIsIncomplete(source);
        } catch (error) {
            if (!(error instanceof Stopped)) show('error', `Error: ${error.message}`);
        }
        deciding = false;
        update();
        if (generation !== mine) return;
        if (inferred) {
            if (input.value !== source) return; // typed on meanwhile
            if (incomplete) newLine(); // a string that is not ended
            else if (incomplete === false) evaluate(source);
            return;
        }

        if (incomplete !== false) return;
        const rest = typedAfter(source, at, input.value);
        if (rest !== null) evaluate(source, rest);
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
            note('Stopped. The session was lost: what you had defined is gone.');
        }
        update();
    }

    function reset() {
        if (running) stop();
        else {
            generation++;
            module = null;
            run?.stop(); // ends anything that was started and never awaited, too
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
            if (event.shiftKey && !modified) { // a new line, as in any textarea, indented if Parinfer is on
                if (parinferOn()) {
                    event.preventDefault();
                    newLine();
                }
                return;
            }
            if (!modified) enter(event);
            else {
                event.preventDefault();
                editor.settled().then(() => evaluate());
            }
        } else if (!modified && !event.shiftKey && !event.altKey) {
            const direction = historyStep(event.key, input.value, input.selectionStart, input.selectionEnd);
            if (direction && recall(direction)) event.preventDefault();
        }
    });
    evaluateButton.addEventListener('click', () => { editor.settled().then(() => evaluate()); input.focus(); });
    newLineButton.addEventListener('click', newLine);
    formatButton.addEventListener('click', async () => {
        input.focus();
        if (!await editor.format()) note('Not formatted: the input is not complete, valid code.');
    });
    stopButton.addEventListener('click', () => { stop(); input.focus(); });
    resetButton.addEventListener('click', reset);
    parinferBox.addEventListener('change', () => { setParinfer(parinferBox.checked); input.focus(); });

    runtime.subscribe((next, message) => {
        state = next;
        // Said here, as nothing may be running to hear of it. What was running is not heard from again.
        if (next === 'crashed') {
            generation++;
            running = false;
            run = null;
            module = null;
            show('error', `Error: ${message}`);
            note('The session was lost: what you had defined is gone.');
        }
        update();
    });

    note('Lispish. Enter evaluates what is complete; Shift+Enter starts a new line; Up and Down recall earlier input; Ctrl+Space lists names.');
    editor.show();
    runtime.start();
    input.focus({ preventScroll: true }); // the page's heading stays in view
}
