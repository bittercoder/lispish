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

const typeKinds = new Set(['record-type', 'class', 'built-in-type', 'type', 'protocol']);

/** A suggestion's detail without the doc that follows it, for where a doc card says that. */
export const briefOf = (detail, kind) => {
    // A type's detail is how it is written or, as for the built-in ones, only its doc.
    if (typeKinds.has(kind) && !detail.startsWith('(')) return '';
    const brief = detail.split(' - ')[0];
    // A " - " inside brackets is code, as in a definition's first line.
    return brief.split(/[([{]/).length === brief.split(/[)\]}]/).length ? brief : detail;
};

/** Which suggestion Up or Down moves to, going round at the ends. */
export const stepSelection = (selected, count, key) =>
    (selected + (key === 'ArrowUp' ? -1 : 1) + count) % count;

const marks = {
    function: 'ƒ', generic: 'ƒ', macro: 'm', 'special-form': 's', value: 'v', local: 'l', keyword: ':', member: '.',
    'record-type': 'r', class: 'c', 'built-in-type': 'c', type: 'c', protocol: 'i', namespace: 'n', command: '>',
};

/** A short mark for what a suggestion is: nothing if that is not known, and a dot for a kind that has no mark. */
export const kindMark = kind => kind ? marks[kind] ?? '·' : '';

/** Pairs of a part and its class, in three lists: what comes before an offset, up to another, and the rest. */
export function splitSegments(parts, from, to) {
    const split = [[], [], []];
    let at = 0;
    for (const [part, name] of parts) {
        [[0, from], [from, to], [to, Infinity]].forEach(([start, end], i) => {
            const piece = part.slice(Math.max(0, start - at), Math.max(0, end - at));
            if (piece) split[i].push([piece, name]);
        });
        at += part.length;
    }

    return split;
}

/**
 * The line from a part of a signature to the call that fills it, as an SVG path and where it ends: down from the part,
 * along under its line at turn, down to the middle of the call's first line and into it. Boxes are as the page measures
 * them, and the path is from the origin box.
 */
export function elbow(part, turn, call, origin) {
    const from = part.left + Math.min(10, part.width / 2) - origin.left;
    const stem = call.left - origin.left - 12;
    const x = call.left - origin.left - 3;
    const y = call.top + call.height / 2 - origin.top;
    return { d: `M ${from} ${part.bottom - origin.top} V ${turn - origin.top} H ${stem} V ${y} H ${x}`, x, y };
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
