// The signature panel: where the cursor is in the call around it and the calls around that one, with the doc card of one
// of them beside it.
import { docCardOf } from './doc-card.js';
import { colouredNodes, create } from './dom.js';
import { segments } from './highlight.js';
import { elbow, splitSegments } from './repl-logic.js';

function svg(tag, attributes) {
    const made = document.createElementNS('http://www.w3.org/2000/svg', tag);
    for (const [name, value] of Object.entries(attributes)) made.setAttribute(name, value);
    return made;
}

// Draws a dotted elbow from the marked part of each row to the row below it.
function join(stairs) {
    const rows = [...stairs.querySelectorAll('button')];
    const origin = stairs.getBoundingClientRect();
    const lines = svg('svg', { class: 'lispish-stair-lines', 'aria-hidden': 'true' });
    rows.slice(1).forEach((row, i) => {
        const part = rows[i].querySelector('mark')?.getBoundingClientRect();
        const call = row.firstElementChild.getClientRects()[0];
        if (!part || !call) return;
        const { d, x, y } = elbow(part, rows[i].getBoundingClientRect().bottom + 4, call, origin);
        lines.append(svg('path', { d }), svg('circle', { cx: x, cy: y, r: 2.5 }));
    });
    stairs.querySelector('svg')?.remove();
    stairs.append(lines);
}

/** 'changed' is called when the size of the panel or the card may no longer be what it was. */
export function createSignaturePanel(runtime, changed) {
    const panel = create('div', { class: 'lispish-signature-panel', role: 'group', 'aria-label': 'Signature' });
    const card = create('div', { class: 'lispish-doc-card lispish-signature-card', role: 'note' });
    panel.hidden = card.hidden = true;
    // So that both can be clicked and scrolled without the input losing its focus, which would close them.
    for (const popup of [panel, card]) popup.addEventListener('mousedown', event => event.preventDefault());

    let calls = []; // innermost first
    let text = '';
    let cursor = 0;
    let selected = 0; // the call whose card is shown
    let carded; // what the card was last asked of
    let shownCard = ''; // what it shows, so that it is rebuilt only when that changes
    let drawn = ''; // the calls that the rows were made from
    let asked = 0;

    const colours = new Map(); // by label, so that a line that is drawn again is in colour at once

    // The signature, coloured as code, with the part that is being written marked.
    function marked({ label, parameters, active }) {
        const line = create('span', {});
        const [from, to] = parameters[active] ?? [label.length, label.length];
        const paint = spans => {
            const [before, current, after] = splitSegments(segments(label, spans), from, to);
            line.replaceChildren(...colouredNodes(before),
                ...current.length ? [create('mark', { class: 'lispish-signature-current' }, ...colouredNodes(current))] : [],
                ...colouredNodes(after));
        };
        paint(colours.get(label) ?? []);
        if (colours.size > 200) colours.clear();
        if (!colours.has(label)) runtime.highlight(label).then(
            spans => {
                colours.set(label, spans);
                paint(spans);
            },
            () => { });
        return line;
    }

    function choice(index, cls, ...children) {
        const button = create('button', { type: 'button', class: cls, 'aria-pressed': String(index === selected) }, ...children);
        button.addEventListener('click', () => {
            selected = index;
            draw();
        });
        return button;
    }

    // The lines are measured, so they are drawn once the rows have a size, and again when it changes.
    const sized = new ResizeObserver(([{ target }]) => {
        if (!target.offsetHeight) return;
        join(target);
        panel.scrollTop = panel.scrollHeight; // the call at the cursor is at the bottom
    });

    function draw() {
        // Outermost first, as the code nests, so the call at the cursor is last.
        const rows = calls.map((call, i) => {
            const row = choice(i, i ? 'lispish-context-row' : 'lispish-signature-line', marked(call));
            row.style.setProperty('--depth', Math.min(calls.length - 1 - i, 6));
            return row;
        }).reverse();
        const stairs = create('div', { class: 'lispish-stairs' }, ...rows);
        const { hint } = calls[0];
        sized.disconnect();
        panel.replaceChildren(stairs, ...hint ? [create('div', { class: 'lispish-signature-hint' }, hint)] : []);
        sized.observe(stairs);
        changed();
    }

    // Not asked while the panel is hidden, as it is for most of the time that a name is being typed.
    async function fillCard() {
        if (!calls.length) return;
        const { name } = calls[selected];
        const wanted = JSON.stringify([name, text]);
        if (wanted === carded) return;
        carded = wanted;
        const mine = ++asked;
        let written = null;
        try {
            if (name && runtime.documentation) written = await runtime.documentation(name, text, cursor);
        } catch {
            // the runtime has gone: there is just no card
        }
        if (mine !== asked) return;
        const next = written ? JSON.stringify([name, written]) : '';
        if (next === shownCard) return;
        shownCard = next;
        card.replaceChildren(...written ? docCardOf(name, written, runtime.highlight) : []);
        card.scrollTop = 0;
        changed();
    }

    return {
        panel,
        card,
        /** Asks for the card of the chosen call, if it is not the one there is; changed is called once it is in. */
        fillCard,
        /** Whether a node is in the panel or its card. */
        holds: node => panel.contains(node) || card.contains(node),
        /** Takes the calls around the cursor, innermost first. */
        set(found, source, at) {
            if (found[0]?.name !== calls[0]?.name || found.length !== calls.length) selected = 0;
            calls = found;
            text = source;
            cursor = at;
            const made = JSON.stringify(found);
            if (calls.length && made !== drawn) draw();
            drawn = made;
        },
        /** Where the call that the panel is about starts, or undefined if it is about none. */
        get start() { return calls[0]?.start; },
    };
}
