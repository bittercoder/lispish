// The Playground: a program that is run, or stepped through in a debugger, and the REPL, as two modes of one page. The
// page has only
//   <div class="lispish-playground">
//   <noscript><p>This page needs JavaScript.</p></noscript>
//   <p class="lispish-loading" role="status">Loading…</p>
//   </div>
// and mountPlaygrounds() replaces what is in it.
import { createRuntime, runtimeStatus, Stopped } from './lispish-client.js';
import { button, create } from './lispish-editor.js';
import { mountRepl } from './lispish-repl.js';
import { followTheme, registerDefaults } from './lispish-visuals.js';
import { appendOutput } from './output-view.js';
import { createCodeView } from './playground-editor.js';
import { createDebugger } from './playground-debugger.js';
import { createExamples, exampleIcon } from './playground-examples.js';
import { createHelp } from './playground-help.js';
import { samples } from './playground-library.js';
import { firstStop } from './playground-logic.js';

registerDefaults();

export function mountPlaygrounds(root = document) {
    followTheme(root);
    for (const element of root.querySelectorAll('.lispish-playground')) mountPlayground(element);
}

const tasks = { run: 'Run your first program', break: 'Set a breakpoint', step: 'Step through the run', repl: 'Ask the REPL a question' };

// Storage can be turned off, and then the introduction is only dismissed until the page is loaded again.
const dismissedKey = 'lispish-introduction-dismissed';

function wasDismissed() {
    try {
        return localStorage.getItem(dismissedKey) === 'true';
    } catch {
        return false;
    }
}

function rememberDismissal() {
    try {
        localStorage.setItem(dismissedKey, 'true');
    } catch {
        // Nothing to keep it in.
    }
}

function introduction(onDismiss) {
    const list = create('ul', { class: 'lispish-tasks' },
        ...Object.entries(tasks).map(([id, words]) => create('li', { 'data-task': id }, words)));
    const part = (text, cls) => create('span', { class: `lispish-${cls}` }, text);
    let dismissed = wasDismissed();
    const element = create('section', { class: 'lispish-card lispish-introduction' },
        button('×', { class: 'lispish-dismiss', 'aria-label': 'Dismiss the introduction', title: 'Dismiss' }, () => {
            dismissed = true;
            rememberDismissal();
            onDismiss();
        }),
        create('h3', {}, 'Lisp in ten seconds'),
        create('p', {}, 'Everything is ', create('em', {}, '(do-this with these)'), '. The first word in the brackets is what happens.'),
        create('p', { class: 'lispish-example-line' },
            part('(', 'bracket1'), part('+', 'head'), ' 1 ', part('(', 'bracket2'), part('*', 'head'), ' 2 3',
            part(')', 'bracket2'), part(')', 'bracket1'), part(' → 7', 'value')),
        create('h3', {}, 'Things to try'),
        list);
    return {
        element,
        get dismissed() {
            return dismissed;
        },
        did: task => list.querySelector(`[data-task="${task}"]`).classList.add('lispish-done'),
    };
}

export function mountPlayground(container, { runtime = createRuntime(), replRuntime } = {}) {
    const intro = introduction(() => showLayout());
    const drafts = new Map(); // sample id to what has been made of its code
    let sample = samples[0];
    let watches = sample.watches;
    let fromLibrary = null; // the last chosen of the further examples, which keeps a chip
    let run = null; // the last run or recording, so that it can be stopped
    let generation = 0; // goes up when what is shown is replaced, so that nothing more of an old run is added
    let running = false;
    let recordingNow = false; // whether what is running is a recording for the debugger
    let ran = false;
    let repl = null;
    let replBusy = false;
    let mode = 'playground';
    let state;
    let shownCount = 0; // how much of a recording's output the page shows
    const nodes = new Set(); // the flow nodes that have breakpoints

    const output = create('pre', { class: 'lispish-output', 'aria-label': 'Output' });
    const empty = create('p', { class: 'lispish-quiet lispish-nothing' }, 'Press Run and see what happens.');
    const party = create('p', { class: 'lispish-party' },
        create('strong', {}, 'You ran your first Lisp! '), 'Now change a name or a number and run it again.');
    party.hidden = true;
    const status = create('span', { class: 'lispish-status', role: 'status' });

    const code = createCodeView(runtime, {
        onEdit: () => {
            drafts.set(sample.id, code.input.value);
            forgetRecording();
        },
        onBreakpoint: () => intro.did('break'),
    });
    const debug = createDebugger({
        highlight: runtime.highlight,
        lines: code.breakpoints,
        nodes,
        onMove: () => intro.did('step'),
        onClose: () => closeDebugger(),
        onAddWatch: expression => {
            watches = [...watches, expression];
            record(debug.at);
        },
        onRemoveWatch: index => {
            watches = watches.filter((_, i) => i !== index);
            record(debug.at);
        },
        onStep: (step, words, recording) => {
            code.highlight(step.line, words);
            showOutput(recording.output.slice(0, step.outputCount), shownCount);
        },
    });

    // from is how many of them are on the page already.
    function showOutput(shown, from = 0) {
        empty.textContent = debug.active ? 'Nothing has been shown yet.' : 'Press Run and see what happens.';
        if (from === 0 || from > shown.length) {
            output.replaceChildren();
            from = 0;
        }
        for (const { kind, text, spans } of shown.slice(from)) appendOutput(output, kind, text, spans, amend);
        shownCount = shown.length;
        empty.hidden = shown.length > 0;
    }

    function amend(source) {
        code.set(source);
        drafts.set(sample.id, source);
        forgetRecording();
        code.input.focus();
    }

    // The program has changed, so what is recorded of it, or being recorded, is of another program.
    function forgetRecording() {
        if (recordingNow) {
            halt();
            update();
        }
        closeDebugger();
    }

    function closeDebugger() {
        if (!debug.active) return;
        debug.close();
        code.highlight(null);
        showLayout();
    }

    // Ends what the last run left going, or is still doing.
    function halt() {
        generation++;
        const last = run;
        run = null;
        if (running) last?.stop();
        else last?.dispose();
        running = recordingNow = false;
    }

    async function carryOut(begin, finish) {
        halt();
        const mine = generation;
        running = true;
        const current = run = begin((kind, shown, spans) => {
            if (generation !== mine) return;
            appendOutput(output, kind, shown, spans, amend);
            empty.hidden = output.childNodes.length > 0;
        });
        update();
        try {
            const result = await current.done;
            if (generation === mine) finish(result);
        } catch (error) {
            if (generation !== mine) return;
            if (!(error instanceof Stopped)) appendOutput(output, 'error', `Error: ${error.message}`);
        }
        if (generation !== mine) return;
        running = recordingNow = false;
        update();
    }

    function runProgram() {
        closeDebugger();
        showOutput([]);
        party.hidden = true;
        carryOut(
            show => runtime.run(code.input.value, show),
            () => {
                intro.did('run');
                party.hidden = ran || output.querySelector('.lispish-error') !== null;
                ran = true;
            });
    }

    // Records the program and opens the debugger at the step given, or else at the first breakpoint.
    function record(step) {
        party.hidden = true;
        carryOut(
            () => runtime.record(code.input.value, watches),
            recording => {
                shownCount = 0;
                debug.open(recording, step ?? firstStop(recording.steps, code.breakpoints, nodes));
                showLayout();
            });
        recordingNow = true;
    }

    function stop() {
        if (mode === 'repl') return repl.stop();
        halt();
        appendOutput(output, 'truncated', 'Stopped.');
        empty.hidden = true;
        update();
    }

    function reset() {
        if (mode === 'repl') return repl.reset();
        drafts.delete(sample.id);
        choose(sample);
    }

    function choose(next) {
        halt();
        closeDebugger();
        sample = next;
        watches = sample.watches ?? [];
        if (!samples.includes(sample)) fromLibrary = sample;
        nodes.clear();
        debug.forget();
        code.breakpoints.clear();
        code.set(drafts.get(sample.id) ?? sample.code);
        party.hidden = true;
        showOutput([]);
        for (const [i, chip] of starters.entries()) chip.setAttribute('aria-pressed', String(samples[i] === sample));
        extra.hidden = !fromLibrary;
        if (fromLibrary) {
            extra.replaceChildren(exampleIcon(fromLibrary.icon), create('strong', {}, fromLibrary.name));
            extra.setAttribute('aria-pressed', String(fromLibrary === sample));
        }
        update();
    }

    const modes = {
        playground: button('Playground', {}, () => pick('playground')),
        repl: button('REPL', {}, () => pick('repl')),
    };
    const resetButton = button('Reset', { title: 'Start again' }, () => reset());
    const stopButton = button('Stop', { title: 'Ends what is running', class: 'lispish-stop' }, () => stop());
    const help = createHelp(runtime);
    const helpButton = button('?', { class: 'lispish-help-button', 'aria-label': 'Help', 'aria-haspopup': 'dialog' },
        () => help.open(mode));

    const starters = samples.map(each => {
        const chip = button('', {}, () => choose(each));
        chip.append(create('strong', {}, each.name), ' ', create('small', {}, each.blurb));
        return chip;
    });
    const extra = button('', { class: 'lispish-extra-sample' }, () => choose(fromLibrary));
    const examples = createExamples(choose);
    const more = button('More examples…', { class: 'lispish-more', 'aria-haspopup': 'dialog' },
        () => examples.open(sample));
    const chips = create('div', { class: 'lispish-samples' }, ...starters, extra, more);

    const runButton = button('▶ Run', { class: 'lispish-primary-button', title: 'Ctrl+Enter or Cmd+Enter' }, runProgram);
    const debugButton = button('Debug step by step', { class: 'lispish-secondary-button', title: 'F8' }, () => record());

    const side = create('div', { class: 'lispish-side-column' }, intro.element, debug.panels);
    const playground = create('div', {},
        create('div', { class: 'lispish-choose' }, create('span', { class: 'lispish-quiet' }, 'Start with'), chips),
        create('div', { class: 'lispish-columns' },
            create('div', { class: 'lispish-main-column' },
                create('section', { class: 'lispish-card lispish-flush' },
                    create('div', { class: 'lispish-run-bar' }, runButton, debugButton, status,
                        create('span', { class: 'lispish-quiet lispish-end' }, 'Click a line number to set a breakpoint')),
                    code.element,
                    debug.controls),
                create('section', { class: 'lispish-card lispish-flush' },
                    create('h3', {}, 'Output'), empty, output, party)),
            side));
    const replView = create('div', { class: 'lispish-repl' });
    replView.hidden = true;

    container.replaceChildren(
        create('div', { class: 'lispish-top' },
            create('span', { class: 'lispish-mode-label', id: 'lispish-mode-label' }, 'Mode'),
            create('div', { class: 'lispish-modes', role: 'group', 'aria-labelledby': 'lispish-mode-label' },
                modes.playground, modes.repl),
            create('span', { class: 'lispish-grow' }),
            resetButton, stopButton, helpButton),
        playground,
        replView,
        help.element,
        examples.element,
        debug.popup);

    function showLayout() {
        debug.controls.hidden = debug.panels.hidden = !debug.active;
        intro.element.hidden = debug.active || intro.dismissed;
        // With nothing to hold, the column would still take width from the program.
        side.hidden = !debug.active && intro.dismissed;
    }

    function update() {
        const busy = mode === 'repl' ? replBusy : running;
        stopButton.disabled = !busy;
        runButton.disabled = debugButton.disabled = running;
        status.textContent = runtimeStatus(state, running || state === 'loading');
        status.classList.toggle('lispish-busy', state === 'loading');
    }

    // The address follows the choice, so that it can be shared: ?mode= is what the page opens in.
    function pick(next) {
        const address = new URL(location.href);
        address.searchParams.set('mode', next);
        history.replaceState(history.state, '', address);
        switchTo(next);
    }

    function switchTo(next) {
        mode = next;
        playground.hidden = mode !== 'playground';
        replView.hidden = mode !== 'repl';
        for (const [name, tab] of Object.entries(modes)) tab.setAttribute('aria-pressed', String(name === mode));
        if (mode === 'repl') {
            repl ??= mountRepl(replView, {
                runtime: replRuntime,
                busy: value => {
                    replBusy = value;
                    update();
                },
            });
            repl.focus();
            intro.did('repl');
        }
        update();
    }

    const actions = {
        F8: () => debug.active ? debug.keys.F8() : record(),
        F9: () => code.toggleAtCursor(),
        F10: event => debug.active && debug.keys.F10(event),
        F11: () => debug.active && debug.keys.F11(),
    };
    // On the document, as the focus falls to the body when a button that has it is disabled.
    container.ownerDocument.addEventListener('keydown', event => {
        const here = event.target === container.ownerDocument.body || container.contains(event.target);
        if (!here || mode !== 'playground' || container.querySelector('dialog[open]') || event.isComposing) return;
        if (event.key === 'Enter' && (event.ctrlKey || event.metaKey)) {
            event.preventDefault();
            code.editor.settled().then(runProgram); // after what was just typed has its brackets
        } else if (actions[event.key] && !event.ctrlKey && !event.metaKey && !event.altKey) {
            event.preventDefault();
            actions[event.key](event);
        }
    });

    runtime.subscribe((next, message) => {
        state = next;
        if (next === 'crashed') {
            halt();
            appendOutput(output, 'error', `Error: ${message}`);
        }
        update();
    });

    choose(sample);
    const asked = new URLSearchParams(location.search).get('mode');
    switchTo(Object.hasOwn(modes, asked) ? asked : 'playground');
    showLayout();
    code.editor.show();
    code.check.show();
    runtime.start();
}
