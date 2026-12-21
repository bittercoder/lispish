// Indent Mode, as Parinfer does it (https://shaunlebron.github.io/parinfer/): the indentation of the code says where
// its forms end, so the brackets that close them are put there for you. Only Indent Mode is here; the other modes are
// for code that is already edited with brackets in mind, which is not what a textarea on a page is.
//
// A line that is indented no further than the bracket of a form is outside that form, so that form is closed at the
// end of the last line of code before it. Closing brackets at the end of a line are not looked at: they are worked out
// again, except those before the cursor, which are what has just been typed. A closing bracket that matches nothing
// is dropped. Strings, comments, #| |# and #\( are not code.

const CODE = 0, STRING = 1, COMMENT = 2, LITERAL = 3;
const closerOf = { '(': ')', '{': '}' };
const isSpace = c => c === ' ' || c === '\t';

// What each character of the text is: code, a string, a comment or a character that is written after #\.
function classify(text) {
    const kinds = new Uint8Array(text.length);
    const n = text.length;
    let i = 0;
    while (i < n) {
        const c = text[i];
        if (c === ';') {
            while (i < n && text[i] !== '\n') kinds[i++] = COMMENT;
        } else if (c === '"') {
            kinds[i++] = STRING;
            let ended = false;
            while (i < n && !ended) {
                const d = text[i];
                kinds[i++] = STRING;
                if (d === '\\' && i < n) kinds[i++] = STRING;
                else ended = d === '"';
            }

            if (!ended) kinds.unfinished = true;
        } else if (c === '#' && text[i + 1] === '|') {
            let depth = 1;
            kinds[i] = kinds[i + 1] = COMMENT;
            i += 2;
            while (i < n && depth > 0) {
                if (text[i] === '|' && text[i + 1] === '#') {
                    depth--;
                    kinds[i] = kinds[i + 1] = COMMENT;
                    i += 2;
                } else if (text[i] === '#' && text[i + 1] === '|') {
                    depth++;
                    kinds[i] = kinds[i + 1] = COMMENT;
                    i += 2;
                } else kinds[i++] = COMMENT;
            }

            if (depth > 0) kinds.unfinished = true;
        } else if (c === '#' && text[i + 1] === '\\' && i + 2 < n && text[i + 2] !== '\n') {
            kinds[i + 2] = LITERAL;
            i += 3;
        } else i++;
    }
    return kinds;
}

// Where an opening bracket's form starts (a # before it belongs to it), and how far in the lines of its body go.
function opening(text, kinds, i, lineStart, col = i - lineStart) {
    const hash = i > lineStart && text[i - 1] === '#' && kinds[i - 1] === CODE;
    col -= hash ? 1 : 0;
    return { close: closerOf[text[i]], col, indent: text[i] === '{' && !hash ? 1 : 2 };
}

/** The brackets that are open at the cursor, outermost first, as { close, col, indent }. */
export function openAt(text, cursor) {
    text = text.slice(0, cursor);
    const kinds = classify(text);
    const stack = [];
    let lineStart = 0;
    for (let i = 0; i < text.length; i++) {
        const c = text[i];
        if (c === '\n') lineStart = i + 1;
        else if (kinds[i] !== CODE) continue;
        else if (c === '(' || c === '{') stack.push(opening(text, kinds, i, lineStart));
        else if ((c === ')' || c === '}') && stack.at(-1)?.close === c) stack.pop();
    }
    return stack;
}

/** The indentation for a new line at the cursor: that of the body of the form that the cursor is in. */
export function nextIndent(text, cursor) {
    if (classify(text.slice(0, cursor)).unfinished) return ''; // a string is not indented
    const form = openAt(text, cursor).at(-1);
    return form ? ' '.repeat(form.col + form.indent) : '';
}

/**
 * The text with the closing brackets that its indentation calls for, and the cursor moved with what is changed around
 * it. The cursor stays before brackets that are put where it is, so that what is typed there goes inside them.
 */
export function indentMode(text, cursor) {
    const kinds = classify(text);
    // Brackets put at the end of the code would go inside what is not ended, and be taken for part of it.
    if (kinds.unfinished) return { text, cursor };
    const rows = text.split('\n');
    const stack = [];
    const lines = []; // what each line comes to: { head, closers, tail } or { raw }
    let lastCode = null;
    let cursorAt = null; // where the cursor is, in terms of its line, until the brackets are known

    let start = 0;
    rows.forEach((row, li) => {
        const end = start + row.length;
        const cursorCol = cursor >= start && cursor <= end && cursorAt === null ? cursor - start : -1;
        const significant = i => kinds[i] !== COMMENT && !(kinds[i] === CODE && (isSpace(text[i]) || text[i] === '\r'));
        let last = start - 1;
        for (let i = end - 1; i >= start; i--) if (significant(i)) { last = i; break; }
        // Spaces between the code and the cursor are kept, so that a space can be typed before the brackets.
        let stop = last + 1;
        if (cursorCol >= 0 && start + cursorCol > stop && [...text.slice(stop, start + cursorCol)].every(isSpace)) {
            stop = start + cursorCol;
        }

        if (last < start && stop === start) {
            lines.push({ raw: row });
            if (cursorCol >= 0) cursorAt = { li, raw: cursorCol };
            start = end + 1;
            return;
        }

        // The brackets at the end of the code are the ones that are worked out again.
        let trail = last + 1;
        while (trail > start && (kinds[trail - 1] === CODE && (text[trail - 1] === ')' || text[trail - 1] === '}' || isSpace(text[trail - 1])))) trail--;
        const line = { head: '', closers: '', tail: text.slice(stop, end) };
        const free = []; // whether each character of the head is code, as spaces in a string are not to be trimmed
        const where = [];
        const insideAtStart = start > 0 && kinds[start - 1] !== CODE;
        let indented = insideAtStart;
        for (let i = start; i < stop; i++) {
            where.push(line.head.length);
            const c = text[i];
            if (kinds[i] === CODE && !isSpace(c) && (c === ')' || c === '}')) {
                const typed = i >= trail && cursorCol >= 0 && i < cursor;
                const keeps = (i < trail || typed) && stack.at(-1)?.close === c;
                if (keeps) {
                    stack.pop();
                    line.head += c;
                    free.push(true);
                }
                continue;
            }

            if (!indented && significant(i)) {
                indented = true;
                const col = line.head.length; // as it comes out, after any brackets before it are dropped
                while (stack.length && stack.at(-1).col >= col) lastCode.closers += stack.pop().close;
            }

            if (kinds[i] === CODE && (c === '(' || c === '{')) stack.push(opening(text, kinds, i, start, line.head.length));
            line.head += c;
            free.push(kinds[i] === CODE);
        }

        where.push(line.head.length);
        const keep = cursorCol >= 0 ? where[Math.min(cursorCol, where.length - 1)] : 0;
        while (line.head.length > keep && free.at(-1) && isSpace(line.head.at(-1))) {
            line.head = line.head.slice(0, -1);
            free.pop();
        }
        if (cursorCol >= 0) {
            cursorAt = cursorCol <= stop - start
                ? { li, head: Math.min(where[cursorCol], line.head.length) }
                : { li, tail: cursorCol - (stop - start) };
        }

        lines.push(line);
        if (line.head) lastCode = line;
        start = end + 1;
    });

    while (stack.length) lastCode.closers += stack.pop().close;

    let offset = 0;
    let at = cursor;
    const out = lines.map((line, li) => {
        const result = line.raw ?? line.head + line.closers + line.tail;
        if (cursorAt?.li === li) {
            at = offset + (line.raw !== undefined ? cursorAt.raw
                : cursorAt.head !== undefined ? cursorAt.head
                    : line.head.length + line.closers.length + cursorAt.tail);
        }
        offset += result.length + 1;
        return result;
    });
    return { text: out.join('\n'), cursor: at };
}
