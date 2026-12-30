// The REPL: what the terminal's does, in a page, as one of the Playground's two modes. It has a runtime, and so a
// worker, to itself: what is defined is kept there, and Stop can only end what runs by ending the worker.
import { createRuntime, runtimeStatus, Stopped } from './lispish-client.js';
import { coloured, create, createEditor, outputLine } from './lispish-editor.js';
import { showRich } from './lispish-visuals.js';
import { atEndOfInput, createHistory, historyStep, overflow, prompt } from './repl-logic.js';

const limits = { entries: 2000, characters: 200_000 };

/** Fills the container, and gives what the buttons beside it do. busy is told whether there is something to stop. */
export function mountRepl(container, { runtime = createRuntime(), busy = () => { } } = {}) {
    const editor = createEditor(runtime, 'Lispish input', { indentOnEnter: false });
    const { input } = editor;
    const promptText = create('span', { class: 'lispish-prompt' });
    const log = create('div', { class: 'lispish-log', role: 'log', 'aria-label': 'REPL output', tabindex: '0' });
    const status = create('span', { class: 'lispish-status', role: 'status' });

    container.replaceChildren(
        log,
        create('div', { class: 'lispish-entry' }, promptText, editor.element),
        create('div', { class: 'lispish-repl-status' }, status));

    const history = createHistory();
    let state;
    let module = null;
    let run = null; // the last run, kept so that what it left running is heard from, and can be stopped
    let generation = 0; // goes up when the session is replaced, so that nothing more of the old one is shown
    let running = false;
    let deciding = false; // whether Enter is waiting to hear if the input is complete

    // What the log may grow to without the page having to scroll: the window, less what is above and below the log.
    function fit() {
        if (!log.offsetParent) return;
        const atEnd = log.scrollHeight - log.scrollTop - log.clientHeight < 8;
        const page = container.closest('main') ?? container;
        const box = log.getBoundingClientRect();
        const around = box.top + scrollY + page.getBoundingClientRect().bottom - box.bottom;
        log.style.setProperty('--lispish-log-max', `${Math.floor(innerHeight - around)}px`);
        if (atEnd) log.scrollTop = log.scrollHeight;
    }
    new ResizeObserver(fit).observe(container); // the input and the status take room from the log as they grow
    addEventListener('resize', fit);

    function update() {
        promptText.textContent = prompt(module);
        busy(running || deciding);
        status.textContent = runtimeStatus(state, running || state === 'loading');
        status.classList.toggle('lispish-busy', state === 'loading');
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

    async function evaluate(source = input.value) {
        if (running || deciding || !source.trim()) return;
        editor.closeSuggestions();
        source = source.trimEnd(); // of the new lines that typing ahead leaves behind
        history.add(source);
        echo(source);
        editor.set('');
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

    // Evaluates what is typed at the end of the input, and otherwise goes on to another line. Parinfer puts the
    // brackets in, so the input is complete unless a string is left open.
    async function enter(event) {
        if (running || deciding) return;
        event.preventDefault(); // as the brackets would be put back after a new line that the key made
        await editor.settled();
        if (running || deciding) return;
        const source = input.value;
        if (!source.trim()) return;
        if (!atEndOfInput(source, input.selectionEnd)) return newLine();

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
        if (generation !== mine || input.value !== source) return; // typed on meanwhile
        if (incomplete) newLine();
        else if (incomplete === false) evaluate(source);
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
            if (event.shiftKey && !modified) {
                event.preventDefault();
                newLine();
            } else if (!modified) enter(event);
            else {
                event.preventDefault();
                editor.settled().then(() => evaluate());
            }
        } else if (!modified && !event.shiftKey && !event.altKey) {
            const direction = historyStep(event.key, input.value, input.selectionStart, input.selectionEnd);
            if (direction && recall(direction)) event.preventDefault();
        }
    });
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

    note('Type in a lispish form and press enter to execute.');
    editor.show();
    runtime.start();

    return {
        reset,
        stop,
        focus: () => input.focus({ preventScroll: true }),
    };
}
