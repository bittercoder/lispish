// The search of the documentation: what is found for what was typed, and in what order. It knows nothing of the page,
// so that it can be tested alone. The index it looks through is search-index.json, which the build writes.

const maxPerPage = 3;
const marks = /[()[\]{}"'`,;]/;

/** The words of a text, in lower case. A name keeps its punctuation, so `swap!` and `&optional` stay whole. */
export function tokenize(text) {
    return text.toLowerCase().split(/[\s()[\]{}"'`,;]+/).filter(word => word.length > 0);
}

// The parts of a name that is joined by hyphens and the like: string-join is also string and join.
function parts(token) {
    const pieces = token.split(/[-/:._>]+/).filter(piece => piece.length > 0);
    return pieces.length > 1 ? pieces : [];
}

const words = text => {
    const set = new Set();
    for (const token of tokenize(text)) {
        set.add(token);
        for (const piece of parts(token)) set.add(piece);
    }
    return [...set];
};

/** Prepares what the build wrote to be searched. */
export function buildIndex(data) {
    return {
        pages: data.pages,
        entries: data.entries.map(entry => ({
            entry,
            page: data.pages[entry.page],
            first: entry.id === '' || data.entries.find(other => other.page === entry.page) === entry,
            heading: words(entry.heading),
            title: words(data.pages[entry.page].title),
            text: words(entry.text),
            code: words(entry.code),
        })),
    };
}

// How well a term matches among the words: all of one, the start of one, or only inside one, which is for a term that
// is long enough for that to mean something, and for a name's marker (as optional in &optional).
function match(list, term) {
    let best = 0;
    for (const word of list) {
        if (word === term) return 3;
        if (word.startsWith(term)) best = Math.max(best, 2);
        else if (term.length >= 3 && word.includes(term)) best = Math.max(best, 1);
    }
    return best;
}

const weights = {
    heading: [0, 30, 60, 100],
    title: [0, 2, 10, 20],
    code: [0, 8, 25, 40],
    text: [0, 3, 12, 20],
};

function score(item, terms, phrase) {
    let total = 0;
    for (const term of terms) {
        let best = 0;
        for (const field of ['heading', 'title', 'code', 'text'])
            best = Math.max(best, weights[field][match(item[field], term)]);
        if (best === 0) return 0; // every word has to be found
        total += best;
    }

    if (item.entry.heading.toLowerCase().includes(phrase)) total += 50;
    if (item.first) total += 10; // the page itself is what is wanted, more often than a part of it
    return total;
}

// Where each of the terms starts in a text, as ranges, for the first place that has one.
function ranges(text, terms, from = 0, to = text.length) {
    const lower = text.toLowerCase();
    const found = [];
    for (const term of terms) {
        let at = lower.indexOf(term, from);
        while (at >= 0 && at < to && !boundary(lower, at)) at = lower.indexOf(term, at + 1);
        if (at >= 0 && at + term.length <= to) found.push([at, at + term.length]);
    }

    return merge(found);
}

// A match is wanted at the start of a word or of a part of a name, or after a marker, as optional in &optional.
const boundary = (lower, at) => at === 0 || /[\s()[\]{}"'`,;\-/:._>&*!?<=+]/.test(lower[at - 1]);

function merge(found) {
    found.sort((a, b) => a[0] - b[0]);
    const merged = [];
    for (const range of found) {
        const last = merged.at(-1);
        if (last && range[0] <= last[1]) last[1] = Math.max(last[1], range[1]);
        else merged.push([...range]);
    }

    return merged;
}

function snippetOf(entry, terms) {
    const inText = ranges(entry.text, terms);
    // The text, where a term is in it, however many are.
    if (inText.length > 0) {
        const width = 110;
        const [start, end] = inText[0];
        let from = Math.max(0, start - 40);
        let to = Math.min(entry.text.length, from + width);
        if (end > to) { to = Math.min(entry.text.length, end + 20); from = Math.max(0, to - width); }
        // Not in the middle of a word.
        if (from > 0) from = (entry.text.indexOf(' ', from) + 1) || from;
        if (to < entry.text.length) to = entry.text.lastIndexOf(' ', to) > end ? entry.text.lastIndexOf(' ', to) : to;
        const cut = (from > 0 ? '…' : '') + entry.text.slice(from, to) + (to < entry.text.length ? '…' : '');
        const shift = (from > 0 ? 1 : 0) - from;
        return {
            kind: 'text',
            text: cut,
            ranges: ranges(entry.text, terms, from, to).map(([a, b]) => [a + shift, b + shift]),
        };
    }

    const lines = entry.code.split('\n');
    const line = lines.find(line => ranges(line, terms).length > 0);
    if (line !== undefined) {
        const shown = line.trim();
        const found = ranges(shown, terms);
        if (found.length > 0) return { kind: 'code', text: shown, ranges: found };
    }

    // Found only in the name of the page, or by the heading.
    return { kind: 'text', text: entry.text.length > 110 ? entry.text.slice(0, 110).replace(/\s+\S*$/, '') + '…' : entry.text, ranges: [] };
}

/**
 * The entries for the text, best first, as {entry, page, url, headingRanges, snippet}. Every word typed has to be found,
 * as a word or the start of one; no page has more than three results.
 */
export function search(index, query, limit = 12) {
    const terms = tokenize(query);
    if (terms.length === 0) return [];
    const phrase = terms.join(' ');

    const scored = [];
    for (const item of index.entries) {
        const value = score(item, terms, phrase);
        if (value > 0) scored.push({ item, value });
    }

    scored.sort((a, b) => b.value - a.value);

    const perPage = new Map();
    const results = [];
    for (const { item } of scored) {
        const count = perPage.get(item.page) ?? 0;
        if (count >= maxPerPage) continue;
        perPage.set(item.page, count + 1);
        results.push({
            entry: item.entry,
            page: item.page,
            url: `${item.page.url}#${item.entry.id}`,
            headingRanges: ranges(item.entry.heading, terms),
            snippet: snippetOf(item.entry, terms),
        });
        if (results.length === limit) break;
    }

    return results;
}
