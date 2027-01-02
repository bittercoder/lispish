// The doc card, shown beside the suggestion list, says of the chosen name what kind of thing it is, how it is written, what it does
// and a call that uses it.
import { colouredNodes, create } from './dom.js';
import { segments } from './highlight.js';
import { codeParts, summaryAndRest } from './card-text.js';

const notes = {
    macro: 'rewrites your code before it runs',
    'special-form': 'built into the language',
    generic: 'picks a method by the types given',
};

const element = (tag, cls, ...children) => create(tag, { class: cls }, ...children);

/** Code in an element, shown plain at first and coloured when the answer comes. */
export function coded(highlight, tag, cls, source) {
    const made = element(tag, cls, source);
    highlight(source).then(
        spans => made.replaceChildren(...colouredNodes(segments(source, spans))),
        () => { });
    return made;
}

// A type's signature adds its bounds to what the panel writes, so its card keeps it.
const keepsSignature = new Set(['type', 'built-in-type', 'record-type', 'constraint']);

/**
 * The nodes of the doc card. highlight is the runtime's, so that code has the colours that it has in the editor. With
 * said, how the name is written is shown beside the card, and is left out of it unless the name is a type's or a constraint's.
 */
export function docCardOf(name, { signature, kind, doc, example, line, retired, types }, highlight, { said = false } = {}) {
    const code = (tag, cls, source) => coded(highlight, tag, cls, source);
    const prose = (cls, text) => element('p', cls, ...codeParts(text).map(([part, found]) => {
        if (!found) return part;
        if (found !== 'code') return element('code', `lispish-doc-card-${found}`, part);
        const bare = part.replace(/^`|`$/g, '');
        return bare.startsWith('(') ? code('code', 'lispish-doc-card-code', bare) : element('code', 'lispish-doc-card-code', bare);
    }));

    const [summary, rest] = doc ? summaryAndRest(doc) : ['', []];
    const legend = [
        signature?.includes('...') ? '... means you can repeat what comes before it' : null,
        /(^|\s)&\s/.test(signature ?? '') ? '& means any number of the arguments that follow' : null,
    ].filter(line => line);

    const title = prose('lispish-doc-card-summary', summary);
    title.prepend(element('code', 'lispish-doc-card-name', name), ' ');

    return [
        element('div', 'lispish-doc-card-head',
            element('span', `lispish-kind-badge lispish-kind-badge-${kind}`, kind.replace(/-/g, ' ')),
            element('span', 'lispish-kind-badge-note', notes[kind] ?? ''),
            ...retired ? [element('span', `lispish-retired-badge lispish-retired-badge-${retired.status}`, retired.status)] : []),
        title,
        ...retired ? [prose(`lispish-doc-card-advice lispish-retired-badge-${retired.status}`, retired.advice)] : [],
        // With no example to label, the line is said of the definition.
        ...line && !example ? [element('div', 'lispish-doc-card-example-label', `Defined on line ${line}`)] : [],
        // One that is written in several ways may have more to say than the panel does.
        ...signature && (!said || keepsSignature.has(kind) || signature.includes(') or (')) ? [code('pre', 'lispish-doc-card-signature', signature)] : [],
        ...rest.map(paragraph => prose('lispish-doc-card-details', paragraph)),
        ...types ? [prose('lispish-doc-card-details', types)] : [],
        ...example ? [element('div', 'lispish-doc-card-example-label', line ? `Declared on line ${line}` : 'Example'), code('pre', 'lispish-doc-card-example', example)] : [],
        ...legend.map(line => element('p', 'lispish-doc-card-legend', line)),
    ];
}
