// How the prose of a docstring is read, for the preview beside the suggestions. Docstrings are plain text, so what in
// them is code is worked out from how it is written.

// The first words of brackets that hold English, and words that code in brackets does not hold.
const asideStarts = /^\((?:a|an|the|as|or|and|in|on|with|so|such|see|default|cancelled|counting|consumer|that|which)\b|^\([A-Z][a-z]*['’ ]|^\(\d/;
const asideWords = /\s(?:the|is|are|it|unless)\s|[a-z], [a-z]/;

// Each kind of code outside brackets: a keyword, a literal, and a name that no English word is written like.
const tokens = [
    ['code', /`[^\s`,.;)]+`?/y],
    ['keyword', /:[a-zA-Z][\w-]*[?!]?/y],
    ['literal', /(?:nil|true|false)(?![\w?!/-])/y],
    ['code', /(?:\*[a-z][\w-]*\*|~@?[a-z]\w*|[a-z][\w-]*(?:\/[a-z<>][\w<>!?-]*)?[?!](?=$|[\s,.;:)])|[a-z][\w-]*\/[a-z<>][\w<>!?-]*)/y],
];

// Where the bracket that closes the one at start is, or -1.
function closing(text, start) {
    let depth = 0;
    let quoted = false;
    for (let i = start; i < text.length; i++) {
        if (text[i] === '"' && text[i - 1] !== '\\') quoted = !quoted;
        else if (!quoted && text[i] === '(') depth++;
        else if (!quoted && text[i] === ')' && --depth === 0) return i;
    }
    return -1;
}

/** The text in order, as pairs of a part and "code", "keyword" or "literal", or null for prose. */
export function codeParts(text) {
    const parts = [];
    let plain = 0;
    const take = (start, end, kind) => {
        if (start > plain) parts.push([text.slice(plain, start), null]);
        parts.push([text.slice(start, end), kind]);
        plain = end;
    };

    for (let i = 0; i < text.length; i++) {
        if (text[i] === '(' && !/\w/.test(text[i - 1] ?? '')) {
            const end = closing(text, i);
            const call = text.slice(i, end + 1);
            if (end > i + 1 && !asideStarts.test(call) && !asideWords.test(call)) {
                take(i, end + 1, 'code');
                i = end;
                continue;
            }
        }
        if (/[\w?!-]/.test(text[i - 1] ?? '')) continue;
        for (const [kind, pattern] of tokens) {
            pattern.lastIndex = i;
            const found = pattern.exec(text);
            if (!found) continue;
            take(i, i + found[0].length, kind);
            i += found[0].length - 1;
            break;
        }
    }

    if (plain < text.length) parts.push([text.slice(plain), null]);
    return parts;
}

/** The first sentence of a doc, and the paragraphs that follow it. */
export function summaryAndRest(doc) {
    const [first, ...others] = doc.trim().split(/\n+/);
    const [, summary, rest] = first.match(/^(.*?(?<!e\.g|i\.e)(?:\.|[!?](?=$|\s+[A-Z])))(?:\s+(.*))?$/) ?? [null, first, ''];
    return [summary, [rest, ...others].filter(part => part)];
}
