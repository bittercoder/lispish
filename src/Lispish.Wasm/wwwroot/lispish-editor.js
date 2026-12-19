// The editor that examples and the REPL type into: a textarea lying over a coloured copy of its text. The copy is
// painted as soon as the text changes, so that what is typed is never hidden while the colours are being asked for.
import { rules, segments, shiftSpans } from './highlight.js';
import { Stopped } from './lispish-client.js';

export function create(tag, attributes = {}, ...children) {
    const element = document.createElement(tag);
    for (const [name, value] of Object.entries(attributes)) element.setAttribute(name, value);
    element.append(...children);
    return element;
}

/** The text as nodes, coloured as the spans say. */
export const coloured = (text, spans) => segments(text, spans).map(([part, cls]) =>
    cls ? create('span', { class: `lispish-${cls}` }, part) : part);

const ruled = text => rules(text).map(([part, name]) =>
    name ? create('span', { class: `lispish-rule lispish-rule-${name}` }, part) : part);

/** What a run showed, of a kind. An error that says how its parts are coloured is shown that way. */
export const outputLine = (kind, text, spans) => create('span',
    { class: spans ? `lispish-${kind} lispish-framed` : `lispish-${kind}` },
    ...spans ? segments(text, spans).map(([part, cls]) =>
        cls ? create('span', { class: `lispish-${cls}` }, ...ruled(part)) : create('span', {}, ...ruled(part))) : [text],
    '\n');

/** Highlighting is not asked for until show() is called, so that nothing loads the runtime before it is wanted. */
export function createEditor(runtime, label) {
    const painted = create('pre', { class: 'lispish-painted', 'aria-hidden': 'true' });
    const input = create('textarea', {
        class: 'lispish-input', 'aria-label': label, spellcheck: 'false', autocomplete: 'off',
        autocapitalize: 'off', autocorrect: 'off', wrap: 'off', rows: '1',
    });
    const element = create('div', { class: 'lispish-editor' },
        create('div', { class: 'lispish-layers' }, painted, input));

    let state;
    let spans = [];
    let text = ''; // what is painted
    let asking = false;
    let visible = false;

    // Something after a final newline gives the empty last line its height.
    const paint = () => painted.replaceChildren(...coloured(text, spans), '​');

    // To be called when the text of the textarea has changed.
    function sync() {
        spans = shiftSpans(spans, text, input.value);
        text = input.value;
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

    // Narrow enough for the code to be seen without scrolling sideways.
    const width = 60;

    function set(value) {
        input.value = value;
        sync();
    }

    // For text that is already coloured, as the page was built, until the runtime says otherwise.
    function seed(value, coloured) {
        input.value = text = value;
        spans = coloured;
        paint();
    }

    // Says whether the code could be formatted. What is typed while the runtime is asked is left as it is.
    async function format() {
        const source = input.value;
        if (!source.trim()) return true;
        let formatted;
        try {
            formatted = await runtime.format(source, width);
        } catch {
            return false; // the runtime says for itself why it failed or was stopped
        }
        if (input.value === source && formatted !== null && formatted !== source) set(formatted);
        return formatted !== null;
    }

    input.addEventListener('input', sync);
    runtime.subscribe(next => state = next);
    paint();

    return {
        element,
        input,
        sync,
        set,
        seed,
        format,
        show() {
            visible = true;
            highlight();
        },
    };
}
