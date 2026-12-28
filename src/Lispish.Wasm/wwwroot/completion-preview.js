// What is shown beside the suggestions about the chosen name: what kind of thing it is, how it is written, what it does
// and a call that uses it.
import { segments } from './highlight.js';
import { codeParts, summaryAndRest } from './preview-text.js';

const notes = {
    macro: 'rewrites your code before it runs',
    'special-form': 'built into the language',
    generic: 'picks a method by the types given',
};

function element(tag, cls, ...children) {
    const made = document.createElement(tag);
    made.className = cls;
    made.append(...children);
    return made;
}

/** Code in an element, shown plain at first and coloured when the answer comes. */
export function coded(highlight, tag, cls, source) {
    const made = element(tag, cls, source);
    highlight(source).then(
        spans => made.replaceChildren(...segments(source, spans).map(([part, name]) =>
            name ? element('span', `lispish-${name}`, part) : part)),
        () => { });
    return made;
}

/**
 * The nodes of the preview. highlight is the runtime's, so that code has the colours that it has in the editor.
 */
export function previewOf({ signature, kind, doc, example, line }, highlight) {
    const code = (tag, cls, source) => coded(highlight, tag, cls, source);
    const prose = (cls, text) => element('p', cls, ...codeParts(text).map(([part, found]) => {
        if (!found) return part;
        if (found !== 'code') return element('code', `lispish-preview-${found}`, part);
        const bare = part.replace(/^`|`$/g, '');
        return bare.startsWith('(') ? code('code', 'lispish-preview-code', bare) : element('code', 'lispish-preview-code', bare);
    }));

    const [summary, rest] = doc ? summaryAndRest(doc) : ['', []];
    const legend = [
        signature?.includes('...') ? '... means you can repeat what comes before it' : null,
        /(^|\s)&\s/.test(signature ?? '') ? '& means any number of the arguments that follow' : null,
    ].filter(line => line);

    return [
        element('div', 'lispish-preview-head',
            element('span', `lispish-preview-kind lispish-preview-kind-${kind}`, kind.replace(/-/g, ' ')),
            element('span', 'lispish-preview-note', notes[kind] ?? '')),
        ...signature ? [code('pre', 'lispish-preview-signature', signature)] : [],
        ...summary ? [prose('lispish-preview-summary', summary)] : [],
        ...rest.map(paragraph => prose('lispish-preview-text', paragraph)),
        ...example ? [element('div', 'lispish-preview-label', line ? `Declared on line ${line}` : 'Example'), code('pre', 'lispish-preview-example', example)] : [],
        ...legend.map(line => element('p', 'lispish-preview-legend', line)),
    ];
}
