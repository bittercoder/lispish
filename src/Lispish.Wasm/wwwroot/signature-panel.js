// The signature panel: where the cursor is in the call around it and the calls around that one, with the doc card of one
// of them beside it.
import { coded, docCardOf } from './doc-card.js';
import { lineAt, placeInCall, signatureParts } from './repl-logic.js';

const views = { stack: 'Stack', path: 'Path', code: 'Code' };
const viewKey = 'lispish-context-view';

function element(tag, attributes, ...children) {
    const made = document.createElement(tag);
    for (const [name, value] of Object.entries(attributes)) made.setAttribute(name, value);
    made.append(...children);
    return made;
}

function storedView() {
    try {
        const stored = localStorage.getItem(viewKey);
        return Object.hasOwn(views, stored) ? stored : 'stack';
    } catch {
        return 'stack'; // storage is turned off
    }
}

/** 'changed' is called when the size of the panel or the card may no longer be what it was. */
export function createSignaturePanel(runtime, changed) {
    const panel = element('div', { class: 'lispish-signature-panel', role: 'group', 'aria-label': 'Signature' });
    const card = element('div', { class: 'lispish-doc-card lispish-signature-card', role: 'note' });
    panel.hidden = card.hidden = true;
    // So that both can be clicked and scrolled without the input losing its focus, which would close them.
    for (const popup of [panel, card]) popup.addEventListener('mousedown', event => event.preventDefault());

    let calls = []; // innermost first
    let text = '';
    let cursor = 0;
    let selected = 0; // the call whose card is shown
    let view = storedView();
    let carded; // what the card was last asked of, so that it does not flicker
    let asked = 0;

    function marked(call) {
        const [before, next, after] = signatureParts(call);
        return [before, ...next ? [element('mark', { class: 'lispish-signature-current' }, next)] : [], after];
    }

    function choice(index, cls, ...children) {
        const button = element('button', { type: 'button', class: cls, 'aria-pressed': String(index === selected) }, ...children);
        button.addEventListener('click', () => {
            selected = index;
            draw();
        });
        return button;
    }

    const contexts = {
        stack: () => calls.slice(1).map((call, i) => choice(i + 1, 'lispish-context-row', ...marked(call))),
        path: () => [element('div', { class: 'lispish-context-path' }, ...calls
            .map((call, i) => choice(i, 'lispish-context-step', call.name ?? call.label.slice(1).split(' ')[0]))
            .reverse())],
        code: () => calls.map((call, i) => {
            const line = lineAt(text, call.start);
            const code = coded(runtime.highlight, 'span', 'lispish-context-code', line.text);
            return choice(i, 'lispish-context-row', element('span', { class: 'lispish-context-line' }, String(line.number)), code);
        }).reverse().map((row, depth) => {
            row.style.setProperty('--depth', depth);
            return row;
        }),
    };

    function switcher() {
        return element('div', { class: 'lispish-context-views', role: 'group', 'aria-label': 'Show the context as' },
            ...Object.entries(views).map(([name, title]) => {
                const button = element('button', { type: 'button', 'aria-pressed': String(name === view) }, title);
                button.addEventListener('click', () => {
                    view = name;
                    try {
                        localStorage.setItem(viewKey, name);
                    } catch {
                        // storage is turned off: the choice lasts as long as the page
                    }
                    draw();
                });
                return button;
            }));
    }

    function draw() {
        const [call] = calls;
        const context = calls.length > 1 ? contexts[view]() : [];
        panel.replaceChildren(
            element('div', { class: 'lispish-signature-place' }, placeInCall(call)),
            choice(0, 'lispish-signature-line', ...marked(call)),
            ...call.hint ? [element('div', { class: 'lispish-signature-hint' }, call.hint)] : [],
            ...context.length ? [
                element('div', { class: 'lispish-context-head' }, element('span', {}, 'Inside'), switcher()),
                element('div', { class: `lispish-context lispish-context-as-${view}` }, ...context),
            ] : []);
        showCard();
        changed();
    }

    async function showCard() {
        const mine = ++asked;
        const { name } = calls[selected];
        if (name === carded) return;
        let written = null;
        try {
            if (name && runtime.documentation) written = await runtime.documentation(name, text, cursor);
        } catch {
            // the runtime has gone: there is just no card
        }
        if (mine !== asked) return;
        carded = name;
        card.replaceChildren(...written ? docCardOf(written, runtime.highlight) : []);
        card.scrollTop = 0;
        changed();
    }

    return {
        panel,
        card,
        /** Takes the calls around the cursor, innermost first. */
        set(found, source, at) {
            if (found[0]?.name !== calls[0]?.name || found.length !== calls.length) selected = 0;
            if (source !== text) carded = undefined;
            calls = found;
            text = source;
            cursor = at;
            if (calls.length) draw();
        },
        /** Where the call that the panel is about starts, or undefined if it is about none. */
        get start() { return calls[0]?.start; },
    };
}
