// The parts of the REPL that need neither a page nor the runtime.

/** Earlier input, stepped through as the terminal does: what was being typed is there again on the way back. */
export function createHistory(size = 500) {
    const entries = [];
    let at = 0; // the entry shown; the number of entries means the new one
    let draft = '';

    function step(to, current) {
        if (to < 0 || to > entries.length) return null;
        if (at === entries.length) draft = current;
        at = to;
        return at === entries.length ? draft : entries[at];
    }

    return {
        add(entry) {
            entries.push(entry);
            if (entries.length > size) entries.shift();
            at = entries.length;
        },
        /** The entry before the one shown, or null if there is none. */
        previous: current => step(at - 1, current),
        next: current => step(at + 1, current),
    };
}

/** Whether a key recalls history ('previous' or 'next'), or is left to move the cursor (null). */
export function historyStep(key, text, selectionStart, selectionEnd) {
    if (selectionStart !== selectionEnd) return null;
    if (key === 'ArrowUp') return text.slice(0, selectionStart).includes('\n') ? null : 'previous';
    if (key === 'ArrowDown') return text.includes('\n', selectionStart) ? null : 'next';
    return null;
}

/** How many of the oldest entries to drop, given the length of each, oldest first. */
export function overflow(lengths, { entries, characters }) {
    let drop = Math.max(0, lengths.length - entries);
    let total = 0;
    for (let i = drop; i < lengths.length; i++) total += lengths[i];
    while (total > characters && drop < lengths.length - 1) total -= lengths[drop++];
    return drop;
}

export const prompt = module => module ? `${module}> ` : '> ';

/** The text with a suggestion taken: it replaces what was typed, from where the completion starts to the cursor. */
export const applyCompletion = (text, start, cursor, item) =>
    ({ text: text.slice(0, start) + item + text.slice(cursor), cursor: start + item.length });

/** Which suggestion Up or Down moves to, going round at the ends. */
export const stepSelection = (selected, count, key) =>
    (selected + (key === 'ArrowUp' ? -1 : 1) + count) % count;

const marks = {
    function: 'ƒ', generic: 'ƒ', macro: 'm', 'special-form': 's', value: 'v', local: 'l', keyword: ':', member: '.',
    'record-type': 'r', class: 'c', 'built-in-type': 'c', type: 'c', protocol: 'i', namespace: 'n', command: '>',
};

/** A short mark for what a suggestion is: nothing if that is not known, and a dot for a kind that has no mark. */
export const kindMark = kind => kind ? marks[kind] ?? '·' : '';

/** A signature as three parts: what comes before the parameter that is next to be written, that parameter, and the rest. */
export function signatureParts({ label, parameters, active }) {
    const part = parameters[active];
    return part ? [label.slice(0, part[0]), label.slice(part[0], part[1]), label.slice(part[1])] : [label, '', ''];
}

/** Where the cursor is in a call, in words; empty where it is past all that the call takes. */
export function placeInCall({ label, parameters, active }) {
    if (active < 0) return 'on the name';
    const part = parameters[active];
    return part ? `at ${label.slice(part[0], part[1])} · ${active + 1} of ${parameters.length}` : '';
}

/** The number of the line that an offset is on, and the code from there to its end, less the brackets that close it. */
export function lineAt(text, offset) {
    const number = text.slice(0, offset).split('\n').length;
    return { number, text: text.slice(offset).split('\n')[0].replace(/[)\s]+$/, '') };
}

/** What to replace to turn one text into another: the part in the middle that differs, or null if they are the same. */
export function changeBetween(before, after) {
    if (before === after) return null;
    const limit = Math.min(before.length, after.length);
    let start = 0;
    while (start < limit && before[start] === after[start]) start++;
    let tail = 0;
    while (tail < limit - start && before.at(-1 - tail) === after.at(-1 - tail)) tail++;
    return { start, end: before.length - tail, insert: after.slice(start, after.length - tail) };
}

/** Whether nothing but closing brackets and white space follows the cursor, as it does at the end of what was typed. */
export const atEndOfInput = (text, cursor) => /^[\s)}]*$/.test(text.slice(cursor));
