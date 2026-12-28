// What a run shows, put into an element a piece at a time.
import { create, outputLine } from './lispish-editor.js';
import { showRich } from './lispish-visuals.js';

/** amend is told of the source with a fix made in it, when a fix's button is pressed. */
export function appendOutput(output, kind, shown, spans, amend) {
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
        if (kind === 'rich') showRich(output, spans, shown, () => outputLine(kind, shown, spans));
        else output.append(outputLine(kind, shown, spans, amend));
    }
}
