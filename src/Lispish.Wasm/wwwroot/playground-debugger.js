// The Playground's debugger: controls that move through a recorded run, and panels for what the step shown holds.
import { create } from './lispish-editor.js';
import { changedNames, hint, nextBreakpoint, nodeCounts, stepOver, story } from './playground-logic.js';

const card = (title, aside, ...children) => create('section', { class: 'lispish-card' },
    create('h3', {}, title, ...aside ? [create('small', {}, ` · ${aside}`)] : []), ...children);

/**
 * onStep is told of each step shown, with the recording; onWatches of the watches when they change, as the run has to
 * be recorded again for them.
 */
export function createDebugger({ lines, nodes, onStep, onWatches, onClose, onMove }) {
    let recording = null;
    let at = 0;
    let watches = [];

    const control = (label, title, action) => {
        const button = create('button', { type: 'button', title }, label);
        button.addEventListener('click', action);
        return button;
    };
    const first = control('⏮', 'Back to the start', () => go(0));
    const back = control('◀ Step back', 'Shift+F10', () => go(at - 1));
    const forward = control('Step ▶', 'F11', () => go(at + 1));
    const over = control('Step over', 'F10', () => go(stepOver(recording.steps, at)));
    const next = control('To next breakpoint ⏭', 'F8', () => go(nextBreakpoint(recording.steps, at, lines, nodes)));
    const close = control('Close debugger', '', () => onClose());
    close.className = 'lispish-quiet';
    const slider = create('input', { type: 'range', min: '0', 'aria-label': 'Move through the run' });
    slider.addEventListener('input', () => go(Number(slider.value)));
    const count = create('span', { class: 'lispish-count' });
    const told = create('p', { class: 'lispish-story', 'aria-live': 'polite' });
    const truncated = create('p', { class: 'lispish-quiet' });

    const controls = create('div', { class: 'lispish-debug-controls' },
        create('div', { class: 'lispish-buttons' }, first, back, forward, over, next, close),
        create('div', { class: 'lispish-timeline' }, slider, count),
        told, truncated);

    const flowList = create('div', { class: 'lispish-flow' });
    const flowCard = card('Flow', 'click a node to break on it', flowList);
    const unfolded = create('p', { class: 'lispish-unfolded' });
    const unfoldCard = card('Unfolding', 'the calculation so far', unfolded);
    const variables = create('dl', { class: 'lispish-values' });
    const watched = create('dl', { class: 'lispish-values' });
    const watchInput = create('input', {
        type: 'text', class: 'lispish-watch', 'aria-label': 'Add a watch expression',
        placeholder: 'Watch something, such as (* n n), then Enter', spellcheck: 'false',
    });
    watchInput.addEventListener('keydown', event => {
        if (event.key !== 'Enter') return;
        event.preventDefault();
        const expression = watchInput.value.trim();
        if (!expression) return;
        watchInput.value = '';
        onWatches(watches = [...watches, expression]);
    });
    const stack = create('ol', { class: 'lispish-stack' });
    const panels = create('div', { class: 'lispish-panels' },
        flowCard, unfoldCard,
        card('Variables', '', variables),
        card('Watch', '', watched, watchInput),
        card('Who is waiting', 'call stack', stack));

    const row = (name, value, ...rest) => create('div', { class: 'lispish-row' },
        create('dt', {}, name), create('dd', {}, value), ...rest);

    function showFlow(step) {
        const entered = recording.steps.filter(s => s.kind === 'node').map(s => s.node);
        const flow = recording.flow.length ? recording.flow : [...new Set(entered)].map(id => ({ id, kind: '', inputs: [] }));
        flowCard.hidden = !flow.length;
        const counts = nodeCounts(recording.steps, at);
        flowList.replaceChildren(...flow.map(node => {
            const active = step.kind === 'node' && step.node === node.id;
            const button = create('button', {
                type: 'button', 'aria-pressed': String(nodes.has(node.id)), 'aria-current': String(active),
                title: node.inputs.length ? `Reads ${node.inputs.join(', ')}` : 'A source',
            },
                create('strong', {}, node.id), create('small', {}, node.kind),
                create('span', { class: 'lispish-grow' }),
                ...active ? [create('span', { class: 'lispish-item' }, step.item)] : [],
                // A source reads nothing, so no item enters it.
                ...node.inputs.length ? [create('small', {}, `${counts.get(node.id) ?? 0} in`)] : []);
            button.addEventListener('click', () => {
                if (!nodes.delete(node.id)) nodes.add(node.id);
                onMove();
                show();
            });
            return button;
        }));
    }

    function show() {
        const step = recording.steps[at];
        slider.max = String(recording.steps.length - 1);
        slider.value = String(at);
        count.textContent = `Step ${at + 1} of ${recording.steps.length}`;
        told.textContent = story(recording.steps, at, recording.output);
        truncated.textContent = recording.truncated
            ? `Only the first ${recording.steps.length - 1} steps were recorded. The output is complete.` : '';
        for (const button of [first, back]) button.disabled = at === 0;
        for (const button of [forward, over, next]) button.disabled = at === recording.steps.length - 1;

        showFlow(step);
        unfoldCard.hidden = !step.unfolded;
        unfolded.textContent = step.unfolded ?? '';

        const changed = changedNames(recording.steps[at - 1]?.variables ?? [], step.variables);
        variables.replaceChildren(...step.variables.map(variable => {
            const line = row(variable.name, variable.value);
            if (changed.has(variable.name)) line.classList.add('lispish-changed');
            return line;
        }));
        if (!step.variables.length) variables.replaceChildren(create('p', { class: 'lispish-quiet' }, 'None yet.'));

        watched.replaceChildren(...step.watches.map((watch, i) => {
            const remove = create('button', { type: 'button', 'aria-label': `Stop watching ${watch.name}` }, '×');
            remove.addEventListener('click', () => onWatches(watches = watches.filter((_, j) => j !== i)));
            const line = row(watch.name, watch.value, remove);
            if (watch.failed) line.classList.add('lispish-unknown');
            return line;
        }));

        stack.replaceChildren(...step.stack.map(frame => create('li', {}, frame.call)));
        onStep(step, hint(recording.steps, at), recording);
    }

    function go(step) {
        if (!recording) return;
        const to = Math.max(0, Math.min(step, recording.steps.length - 1));
        if (to === at) return;
        at = to;
        onMove();
        show();
    }

    return {
        controls,
        panels,
        get active() {
            return recording !== null;
        },
        open(next, expressions, start) {
            recording = next;
            watches = expressions;
            at = Math.max(0, Math.min(start, recording.steps.length - 1));
            show();
        },
        close() {
            recording = null;
        },
        get at() {
            return at;
        },
        keys: {
            F8: () => next.click(),
            F10: event => (event.shiftKey ? back : over).click(),
            F11: () => forward.click(),
        },
    };
}
