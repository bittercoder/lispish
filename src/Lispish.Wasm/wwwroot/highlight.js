// What the editor needs to colour its text: the spans come from the runtime, as {start, length, class}, and arrive
// after the text they are for has been shown, so the last ones have to serve in the meantime.

/** The text in order, as pairs of a part and its class, or null where it is plain. */
export function segments(text, spans) {
    const parts = [];
    let done = 0;
    for (const { start, length, class: cls } of spans) {
        if (start >= text.length) break;
        if (start > done) parts.push([text.slice(done, start), null]);
        done = Math.min(start + length, text.length);
        parts.push([text.slice(start, done), cls]);
    }

    if (done < text.length) parts.push([text.slice(done), null]);
    return parts;
}

/** The spans of the old text, moved to where what they cover is in the new. */
export function shiftSpans(spans, before, after) {
    const limit = Math.min(before.length, after.length);
    let prefix = 0;
    while (prefix < limit && before[prefix] === after[prefix]) prefix++;
    let suffix = 0;
    while (suffix < limit - prefix && before.at(-1 - suffix) === after.at(-1 - suffix)) suffix++;

    const removedEnd = before.length - suffix;
    const delta = after.length - before.length;
    // A position in what was replaced goes to the start of what replaced it, or its end.
    const moveStart = at => at < prefix ? at : at >= removedEnd ? at + delta : after.length - suffix;
    const moveEnd = at => at <= prefix ? at : at > removedEnd || removedEnd === prefix ? at + delta : prefix;

    return spans
        .map(({ start, length, class: cls }) => {
            const from = moveStart(start);
            return { start: from, length: moveEnd(start + length) - from, class: cls };
        })
        .filter(span => span.length > 0);
}

// The characters that draw the frame of an error. A font's do not reach from one line to the next, so each is named for
// the style sheet to draw it instead.
const frame = { '│': 'v', '─': 'h', '┌': 'tl', '╭': 'arc', '╰': 'bl' };

/** The text in order, as pairs of a part and the name of the line it draws, or null where it is text. */
export const rules = text => text.split(/([│─┌╭╰])/).filter(part => part).map(part => [part, frame[part] ?? null]);

/** The spans of text that was coloured when the page was built, given as pairs of a part and its class, or null. */
export function spansOfParts(parts) {
    const spans = [];
    let start = 0;
    for (const [part, cls] of parts) {
        if (cls) spans.push({ start, length: part.length, class: cls });
        start += part.length;
    }

    return spans;
}
