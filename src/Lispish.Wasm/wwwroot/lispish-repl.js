// The REPL: what the terminal's does, in a page. The page has only
//   <div class="lispish-repl"><p>The REPL needs JavaScript.</p></div>
// and mountRepls() fills it. A REPL has a runtime, and so a worker, to itself: what is defined is kept there, and
// Stop can only end what runs by ending the worker.
import { createRuntime, Stopped } from './lispish-client.js';
import { coloured, create, createEditor, outputLine } from './lispish-editor.js';
import { createSlowness } from './slow.js';
import { applyCompletion, createHistory, historyStep, overflow, prompt, stepSelection, typedAfter } from './repl-logic.js';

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
    const formatButton = button('Format', 'Lays the input out');
    const stopButton = button('Stop', 'Ends what is running. What has been defined is lost.');
    const resetButton = button('Reset', 'Start again, with nothing defined');
    const status = create('span', { class: 'lispish-status', role: 'status' });
    stopButton.hidden = true;
    const offerStop = createSlowness(shown => stopButton.hidden = !shown);

    const menu = create('ul', { class: 'lispish-completions', role: 'listbox', 'aria-label': 'Suggestions' });
    menu.hidden = true;

    container.replaceChildren(
        log,
        create('div', { class: 'lispish-entry' }, promptText, create('div', { class: 'lispish-field' }, editor.element, menu)),
        create('div', { class: 'lispish-toolbar' }, evaluateButton, newLineButton, formatButton, stopButton, resetButton, status));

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
        status.textContent = state === 'loading' ? 'Loading the runtime (about 8 MB)…'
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
                log.append(outputLine(kind, shown, spans));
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

    // What is left in the input afterwards is what was typed while finding out that the source was complete.
    async function evaluate(source = input.value, rest = '') {
        if (running || deciding || !source.trim()) return;
        closeMenu();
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

    function newLine() {
        input.setRangeText('\n', input.selectionStart, input.selectionEnd, 'end');
        editor.sync();
        input.focus();
        input.scrollIntoView({ block: 'nearest' });
    }

    // Evaluates what is complete, and otherwise goes on to another line. The key itself makes the new line, so that
    // nothing typed while the runtime is asked is lost, and the line is taken away again if the input was complete.
    async function enter(event) {
        if (running || deciding) return;
        const source = input.value;
        if (!source.trim()) {
            event.preventDefault();
            return;
        }

        input.setSelectionRange(input.selectionEnd, input.selectionEnd); // so that the new line replaces nothing
        const at = input.selectionEnd;
        const mine = generation;
        deciding = true;
        update();
        let incomplete = null;
        try {
            incomplete = await runtime.isIncomplete(source);
        } catch (error) {
            if (!(error instanceof Stopped)) show('error', `Error: ${error.message}`);
        }
        deciding = false;
        update();
        if (incomplete !== false || generation !== mine) return;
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

    // Suggestions for the name being typed, shown below the input. As in the terminal, Up and Down choose one, Tab
    // (or Enter, once one is chosen) takes it, and Esc closes the list.
    let suggestions = { start: 0, items: [] };
    let selected = 0;
    let chosen = false; // whether Up or Down has been used
    let asked = 0; // goes up with each request and each close, so that an answer that is no longer wanted is dropped

    const menuOpen = () => !menu.hidden;

    function closeMenu() {
        asked++;
        suggestions = { start: 0, items: [] };
        menu.hidden = true;
        menu.replaceChildren();
        input.removeAttribute('aria-activedescendant');
    }

    function showSelection() {
        [...menu.children].forEach((item, i) => {
            item.setAttribute('aria-selected', String(i === selected));
            if (i === selected) {
                input.setAttribute('aria-activedescendant', item.id);
                item.scrollIntoView({ block: 'nearest' });
            }
        });
    }

    function openMenu(found) {
        suggestions = found;
        selected = 0;
        chosen = false;
        menu.replaceChildren(...found.items.map((item, i) => {
            const entry = create('li', { role: 'option', id: `lispish-completion-${i}` }, item);
            // Mouse down, not click, so that the input keeps its focus.
            entry.addEventListener('mousedown', event => {
                event.preventDefault();
                selected = i;
                acceptCompletion();
            });
            return entry;
        }));
        menu.hidden = false;
        showSelection();
    }

    function acceptCompletion() {
        const item = suggestions.items[selected];
        const { text, cursor } = applyCompletion(input.value, suggestions.start, input.selectionStart, item);
        closeMenu();
        editor.set(text);
        input.setSelectionRange(cursor, cursor);
        input.focus();
    }

    // Asked for as the text changes, and not while code runs, as the answer would wait for it.
    async function suggest() {
        const mine = ++asked;
        const { selectionStart: cursor, selectionEnd, value } = input;
        if (state !== 'ready' || running || cursor !== selectionEnd) return closeMenu();
        try {
            const found = await runtime.complete(value, cursor);
            if (mine !== asked || input.value !== value || input.selectionStart !== cursor) return;
            if (found.items.length === 0) closeMenu();
            else openMenu(found);
        } catch {
            if (mine === asked) closeMenu(); // stopped, or the runtime has gone: nothing to suggest
        }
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
        if (menuOpen() && !modified && !event.altKey) {
            if (event.key === 'ArrowUp' || event.key === 'ArrowDown') {
                selected = stepSelection(selected, suggestions.items.length, event.key);
                chosen = true;
                showSelection();
                event.preventDefault();
                return;
            }
            if (event.key === 'Tab' && !event.shiftKey || event.key === 'Enter' && chosen && !event.shiftKey) {
                acceptCompletion();
                event.preventDefault();
                return;
            }
            if (event.key === 'Escape') {
                closeMenu();
                event.preventDefault();
                return;
            }
        }
        if (event.key === 'Enter') {
            if (event.shiftKey && !modified) return; // a new line, as in any textarea
            if (!modified) enter(event);
            else {
                event.preventDefault();
                evaluate();
            }
        } else if (!modified && !event.shiftKey && !event.altKey) {
            const direction = historyStep(event.key, input.value, input.selectionStart, input.selectionEnd);
            if (direction && recall(direction)) event.preventDefault();
        }
    });
    input.addEventListener('input', suggest);
    // Moving the cursor leaves what was being typed.
    input.addEventListener('keyup', event => {
        if (['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) closeMenu();
    });
    input.addEventListener('click', closeMenu);
    input.addEventListener('blur', closeMenu);
    evaluateButton.addEventListener('click', () => { evaluate(); input.focus(); });
    newLineButton.addEventListener('click', newLine);
    formatButton.addEventListener('click', async () => {
        input.focus();
        if (!await editor.format()) note('Not formatted: the input is not complete, valid code.');
    });
    stopButton.addEventListener('click', () => { stop(); input.focus(); });
    resetButton.addEventListener('click', reset);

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

    note('Lispish. Enter evaluates what is complete; Shift+Enter starts a new line; Up and Down recall earlier input.');
    editor.show();
    runtime.start();
    input.focus({ preventScroll: true }); // the page's heading stays in view
}
