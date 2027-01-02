// The editor that examples and the REPL type into: a textarea lying over a coloured copy of its text. The copy is
// painted as soon as the text changes, so that what is typed is never hidden while the colours are being asked for.
import { docCardOf } from './doc-card.js';
import { colouredNodes, create } from './dom.js';
import { rules, segments, shiftSpans } from './highlight.js';
import { Stopped } from './lispish-client.js';
import { applyCompletion, briefOf, changeBetween, kindMark, stepSelection } from './repl-logic.js';
import { createSignaturePanel } from './signature-panel.js';

/** The text as nodes, coloured as the spans say. */
export const coloured = (text, spans) => colouredNodes(segments(text, spans));

const ruled = text => rules(text).map(([part, name]) =>
    name ? create('span', { class: `lispish-rule lispish-rule-${name}` }, part) : part);

/** What a run showed, of a kind. An error that says how its parts are coloured is shown that way; rich output, which gives what it is instead, is shown as its text. */
// An error that can be put right comes with {spans, fixes}: apply is told of the source with a fix made in it, when its
// button is pressed.
export const outputLine = (kind, text, shape, apply) => {
    const spans = Array.isArray(shape) ? shape : shape?.spans;
    const fixes = (apply && shape?.fixes) || [];
    return create('span',
        { class: spans ? `lispish-${kind} lispish-framed` : `lispish-${kind}` },
        ...spans ? segments(text, spans).map(([part, cls]) =>
            cls ? create('span', { class: `lispish-${cls}` }, ...ruled(part)) : create('span', {}, ...ruled(part))) : [text],
        '\n',
        ...fixes.map(fix => {
            const hint = 'Click to put the suggested fix in the editor';
            const title = fixes.length === 1 ? `${fix.title}\n${hint}` : hint;
            const button = create('button', { type: 'button', class: 'lispish-fix', title },
                fixes.length === 1 ? 'Apply fix' : `Apply: ${fix.title}`);
            button.addEventListener('click', () => apply(fix.source));
            return button;
        }),
        ...fixes.length ? ['\n'] : []); // so that what follows is not beside the buttons
};

export { create };

export function button(label, attributes, action) {
    const element = create('button', { type: 'button', ...attributes }, label);
    element.addEventListener('click', action);
    return element;
}

/** Highlighting is not asked for until show() is called, so that nothing loads the runtime before it is wanted. */
let editors = 0;

export function createEditor(runtime, label, { indentOnEnter = true } = {}) {
    const listId = `lispish-suggestions-${++editors}`;
    const painted = create('pre', { class: 'lispish-painted', 'aria-hidden': 'true' });
    const input = create('textarea', {
        class: 'lispish-input', 'aria-label': label, spellcheck: 'false', autocomplete: 'off',
        autocapitalize: 'off', autocorrect: 'off', wrap: 'off', rows: '1',
    });
    const field = create('div', { class: 'lispish-editor' },
        create('div', { class: 'lispish-layers' }, painted, input));
    // Fixed in place, so that the box that an example is clipped to does not clip it.
    const suggestionList = create('ul', { class: 'lispish-suggestions', role: 'listbox', 'aria-label': 'Suggestions' });
    suggestionList.hidden = true;
    // What the chosen suggestion is and does, beside the list.
    const docCard = create('div', { class: 'lispish-doc-card', role: 'note' });
    docCard.hidden = true;
    // So that it can be scrolled without the input losing its focus, which would close the list.
    docCard.addEventListener('mousedown', event => event.preventDefault());
    const signaturePanel = createSignaturePanel(runtime, () => placeSignature());
    let dismissed; // where the call starts that Esc closed the panel on
    let popupsChanged = () => { };
    const element = create('div', { class: 'lispish-field' }, field, suggestionList, docCard, signaturePanel.panel, signaturePanel.card);

    let state;
    let spans = [];
    let text = ''; // what is painted
    let asking = false;
    let visible = false;
    let warm = false; // whether the runtime has answered once, as it is slow to when it is loading, and typing is not to wait for it

    // Something after a final newline gives the empty last line its height.
    const paint = () => painted.replaceChildren(...coloured(text, spans), '​');

    // To be called when the text of the textarea has changed.
    function sync() {
        spans = shiftSpans(spans, text, input.value);
        text = input.value;
        paint();
        highlight();
    }

    // One request at a time, and another if the text has changed meanwhile.
    async function highlight() {
        if (asking || !visible || state === 'failed') return;
        asking = true;
        let asked;
        do {
            asked = text;
            try {
                const answer = await runtime.highlight(asked);
                warm = true;
                if (asked === text) {
                    spans = answer;
                    paint();
                }
            } catch (error) {
                if (!(error instanceof Stopped)) break;
                asked = null; // lost with the worker, so ask the new one
            }
        } while (asked !== text);
        asking = false;
    }

    function set(value) {
        input.value = value;
        seen = { value, cursor: input.selectionStart };
        sync();
    }

    // For text that is already coloured, as the page was built, until the runtime says otherwise.
    function seed(value, coloured) {
        input.value = text = value;
        seen = { value, cursor: 0 };
        spans = coloured;
        paint();
    }

    let signing = 0; // goes up with each request, so that an answer that is no longer wanted is dropped
    let signed; // what was last asked of, so that one move of the cursor that is told of twice is asked of once
    async function showSignature() {
        const { selectionStart: cursor, selectionEnd, value } = input;
        if (!runtime.signatures || state !== 'ready' || cursor !== selectionEnd) return hideSignature();
        const asked = `${cursor}:${value}`;
        if (asked === signed) return;
        signed = asked;
        const mine = ++signing;
        let calls = [];
        try {
            calls = await runtime.signatures(value, cursor);
        } catch {
            // stopped, or the runtime has gone: there is nothing to show
        }
        if (mine !== signing) return;
        signaturePanel.set(calls, value, cursor);
        placeSignature();
    }

    function hideSignature() {
        signed = undefined;
        signaturePanel.set([], '', 0);
        placeSignature();
    }

    // The panel gives way to the suggestion list, which goes in the same place, and shows only while the input has the focus.
    function placeSignature() {
        const { start } = signaturePanel;
        if (start !== dismissed) dismissed = undefined;
        const shown = start !== undefined && dismissed === undefined && suggestionList.hidden && document.activeElement === input;
        signaturePanel.panel.hidden = !shown;
        if (shown) signaturePanel.fillCard();
        signaturePanel.card.hidden = !shown || !signaturePanel.card.hasChildNodes();
        if (!shown) return popupsChanged();
        const cursor = placeOf(input.selectionStart);
        const opening = placeOf(start);
        const left = opening.top === cursor.top ? opening.left : cursor.left;
        placePopups(signaturePanel.panel, signaturePanel.card, { left, top: cursor.top, bottom: cursor.bottom });
        popupsChanged();
    }

    // Suggestions for the name being typed. As in the terminal, Up and Down choose one, Tab (or Enter, once one is
    // chosen) takes it, and Esc closes the list.
    let suggestions = { start: 0, items: [] };
    let selected = 0;
    let chosen = false; // whether Up or Down has been used
    let asked = 0; // goes up with each request and each close, so that an answer that is no longer wanted is dropped

    function closeSuggestions() {
        asked++;
        suggestions = { start: 0, items: [] };
        suggestionList.hidden = true;
        docCard.hidden = true;
        suggestionList.replaceChildren();
        input.removeAttribute('aria-activedescendant');
        placeSignature();
    }

    function showSelection() {
        [...suggestionList.children].forEach((item, i) => {
            item.setAttribute('aria-selected', String(i === selected));
            if (i === selected) {
                input.setAttribute('aria-activedescendant', item.id);
                item.scrollIntoView({ block: 'nearest' });
            }
        });
        showDocCard();
    }

    // The documentation of the chosen name, once the runtime has it. An answer for one that is no longer chosen is dropped.
    let documented = 0;
    async function showDocCard() {
        const mine = ++documented;
        const name = suggestions.items[selected];
        if (!name || !runtime.documentation) return void (docCard.hidden = true);
        let written = null;
        try {
            written = await runtime.documentation(name, input.value, input.selectionStart);
        } catch {
            // the runtime has gone: there is just no documentation
        }
        if (mine !== documented || suggestions.items[selected] !== name) return;
        docCard.hidden = !written;
        docCard.replaceChildren(...written ? docCardOf(name.replace(/^\(/, ''), written, runtime.highlight) : []);
        docCard.scrollTop = 0;
        place();
    }

    // Where a character of the text is on the page, found in the painted copy, which is laid out as the textarea is. A
    // place on the boundary of two parts is the start of the later one, so that the start of a line is on that line. The
    // place after the last character is the right edge of it.
    function placeOf(offset) {
        const walker = document.createTreeWalker(painted, NodeFilter.SHOW_TEXT);
        let at = 0;
        let last = null;
        for (let node = walker.nextNode(); node; node = walker.nextNode()) {
            if (offset < at + node.data.length) {
                const range = document.createRange();
                range.setStart(node, offset - at);
                range.setEnd(node, offset - at + 1);
                const box = range.getBoundingClientRect();
                if (box.height > 0) return box;
            }
            at += node.data.length;
            if (node.data.length) last = node;
        }
        if (last) {
            const range = document.createRange();
            range.setStart(last, last.data.length - 1);
            range.setEnd(last, last.data.length);
            const box = range.getBoundingClientRect();
            if (box.height > 0) return { left: box.right, right: box.right, top: box.top, bottom: box.bottom, height: box.height };
        }
        return field.getBoundingClientRect();
    }

    // Under the word being completed.
    const place = () => {
        placePopups(suggestionList, docCard, placeOf(suggestions.start));
        popupsChanged();
    };

    // What of the editor's popups is on screen, for what is to keep clear of them and not say what they say.
    const popups = () => ({
        rects: [signaturePanel.panel, signaturePanel.card, suggestionList, docCard]
            .filter(popup => !popup.hidden).map(popup => popup.getBoundingClientRect()),
        carded: signaturePanel.carded,
        listOpen: !suggestionList.hidden,
    });

    // Under a line, or over it if there is not room below, so that it is over the input and not over the example around it.
    function placePopups(main, side, line) {
        main.style.left = `${Math.max(0, Math.min(line.left, innerWidth - main.offsetWidth - 8))}px`;
        const below = innerHeight - line.bottom;
        if (below >= main.offsetHeight + 4 || below >= line.top) {
            main.style.top = `${line.bottom + 2}px`;
            main.style.bottom = 'auto';
        } else {
            main.style.bottom = `${innerHeight - line.top + 2}px`;
            main.style.top = 'auto';
        }
        // The doc card goes on the right, level with the top and moved up if it would leave the page. With no room there
        // it goes under or over, whichever side has more, and is cut to fit.
        const box = main.getBoundingClientRect();
        const room = innerWidth - box.right - 8;
        const beside = room >= 280;
        const spaceBelow = innerHeight - box.bottom - 12;
        const spaceAbove = box.top - 12;
        side.style.left = `${beside ? box.right + 4 : box.left}px`;
        side.style.width = `${Math.min(520, beside ? room : box.width)}px`;
        side.style.maxHeight = `${Math.min(440, beside ? innerHeight - 16 : Math.max(spaceBelow, spaceAbove))}px`;
        const top = beside ? Math.min(box.top, innerHeight - side.offsetHeight - 8)
            : spaceBelow >= spaceAbove ? box.bottom + 4
            : box.top - side.offsetHeight - 4;
        side.style.top = `${Math.max(8, top)}px`;
    }

    function openSuggestions(found) {
        suggestions = found;
        selected = 0;
        chosen = false;
        suggestionList.replaceChildren(...found.items.map((item, i) => {
            const kind = found.kinds?.[i];
            const said = found.details?.[i];
            const detail = said && runtime.documentation ? briefOf(said, kind) : said;
            const entry = create('li', { role: 'option', id: `${listId}-${i}` },
                create('span', { class: 'lispish-suggestion-name' },
                    ...kind ? [create('span', { class: 'lispish-kind-mark', title: kind.replace(/-/g, ' '), 'aria-hidden': 'true' }, kindMark(kind))] : [],
                    item),
                ...detail ? [create('small', { class: 'lispish-suggestion-detail' }, detail)] : []);
            // Mouse down, not click, so that the input keeps its focus.
            entry.addEventListener('mousedown', event => {
                event.preventDefault();
                selected = i;
                accept();
            });
            return entry;
        }));
        suggestionList.hidden = false;
        placeSignature();
        place();
        showSelection();
    }

    function accept() {
        const { text: taken, cursor } = applyCompletion(
            input.value, suggestions.start, input.selectionStart, suggestions.items[selected]);
        replace(taken);
        input.setSelectionRange(cursor, cursor);
    }

    // Puts other text in the place of the input's, as typing does, so that it can be undone and is heard of.
    function replace(value) {
        input.focus();
        const change = changeBetween(input.value, value);
        if (change) edit(change.start, change.end, change.insert);
        closeSuggestions();
    }

    // With all, every name is offered, even where none has been started.
    async function suggest(all = false) {
        const mine = ++asked;
        const { selectionStart: cursor, selectionEnd, value } = input;
        if (!runtime.complete || state !== 'ready' || cursor !== selectionEnd) return closeSuggestions();
        try {
            const found = await runtime.complete(value, cursor, all);
            if (mine !== asked || input.value !== value || input.selectionStart !== cursor) return;
            // The values of a parameter wait to be asked for, as the list would hide the hint that shows them.
            const unasked = !all && found.start === cursor && found.kinds?.every(kind => kind === 'keyword');
            if (found.items.length === 0 || unasked) closeSuggestions();
            else openSuggestions(found);
        } catch {
            if (mine === asked) closeSuggestions(); // stopped, or the runtime has gone: nothing to suggest
        }
    }

    // Adds the brackets that finish what is open at the cursor, there.
    async function close() {
        const { value, selectionStart: cursor, selectionEnd } = input;
        let closers;
        try {
            closers = await runtime.closers(value, cursor);
        } catch {
            return;
        }
        if (!closers || input.value !== value || input.selectionStart !== cursor || input.selectionEnd !== selectionEnd) return;
        edit(cursor, selectionEnd, closers);
    }

    // Replaces part of the text the way typing does, so that undo still works, and the input event that follows says so.
    let editing = false;
    function edit(start, end, insert) {
        editing = true;
        try {
            const expected = input.value.slice(0, start) + insert + input.value.slice(end);
            input.setSelectionRange(start, end);
            if (document.activeElement === input) {
                if (insert) document.execCommand('insertText', false, insert);
                else document.execCommand('delete');
            }

            if (input.value !== expected) {
                input.setRangeText(insert, start, end, 'end');
                input.dispatchEvent(new Event('input', { bubbles: true }));
            }
        } finally {
            editing = false;
        }
    }

    // A new line, indented as the body of the form that the cursor is in. The line is started at once,
    // so that a key is never lost to the runtime being asked, and the indentation is added if nothing has been typed since.
    async function newLine() {
        const { selectionStart, selectionEnd } = input;
        edit(selectionStart, selectionEnd, '\n');
        if (!warm) return;
        const { value, selectionStart: at } = input;
        let indent = '';
        try {
            indent = await runtime.parinferIndent(value, at);
        } catch {
            return; // stopped, or the runtime has gone: no indentation
        }

        if (indent && input.value === value && input.selectionStart === at) edit(at, at, indent);
    }

    // The text and where the cursor was after the last edit that was dealt with, which is what the next one changed.
    let seen = { value: '', cursor: 0 };

    // Parinfer: what has been typed is followed by the closing brackets that the indentation calls for, and changes to the
    // indentation of a line move what is inside it. The runtime does it, and an answer for text that has been typed on
    // from is dropped, as the next edit asks again for all of it.
    let pending = Promise.resolve(); // the inference that is under way
    const infer = event => void (pending = inferring(event));
    let held = ''; // the closing brackets that inference put after the cursor, while editing carries on in front of them
    const closersAt = (value, at) => /^[)\]}]*/.exec(value.slice(at))[0];

    async function inferring(event) {
        const { value, selectionStart, selectionEnd } = input;
        const before = seen;
        seen = { value, cursor: selectionStart };
        if (editing) return;
        const from = Math.min(selectionStart, before.cursor);
        const atCursor = value.startsWith(held, selectionStart)
            && value.slice(0, from) === before.value.slice(0, from)
            && value.slice(selectionStart) === before.value.slice(before.cursor);
        if (!atCursor) held = '';
        if (event.isComposing || !warm || event.inputType?.startsWith('history')
            || selectionStart !== selectionEnd) return;
        // A comment would take in the brackets that are waiting after the cursor, so they are inferred afresh, before it.
        // A ';' in a string is taken for one too, which does no harm.
        const dropped = /;[^\n]*$/.test(value.slice(0, selectionStart)) ? held : '';
        const without = (text, at) => text.slice(0, at) + text.slice(at + dropped.length);
        let result;
        try {
            result = await runtime.parinfer('smart', without(before.value, before.cursor),
                without(value, selectionStart), selectionStart, before.cursor);
        } catch {
            return; // stopped, or the runtime has gone: it is left as it is
        }

        if (!result.success || input.value !== value || input.selectionStart !== selectionStart) return;
        const change = changeBetween(value, result.text);
        if (change) edit(change.start, change.end, change.insert);
        const left = input.selectionStart;
        input.setSelectionRange(result.cursor, result.cursor);
        seen = { value: input.value, cursor: result.cursor };
        const existing = closersAt(without(value, selectionStart), selectionStart);
        const now = closersAt(input.value, result.cursor);
        const kept = !dropped && existing.startsWith(held) ? held.length : 0;
        held = now.endsWith(existing) ? now.slice(0, now.length - existing.length + kept) : '';
        // The edit's input event asked with the cursor where the edit left it, not where it has been put back.
        if (change && left !== result.cursor) suggest();
    }

    // Before any other listener of the input's keys, so that a key that the list uses is not also used by them.
    input.addEventListener('keydown', event => {
        if (event.ctrlKey && event.key === ' ' && !event.metaKey && !event.altKey && !event.shiftKey && !event.isComposing) {
            event.preventDefault();
            event.stopImmediatePropagation();
            suggest(true);
            return;
        }
        if (event.ctrlKey && event.key === ']' && !event.metaKey && !event.altKey && !event.isComposing) {
            event.preventDefault();
            event.stopImmediatePropagation();
            close();
            return;
        }
        if (indentOnEnter && event.key === 'Enter' && suggestionList.hidden && !event.isComposing && !event.ctrlKey && !event.metaKey
            && !event.altKey) {
            event.preventDefault();
            newLine();
            return;
        }
        if (event.key === 'Escape' && !signaturePanel.panel.hidden) {
            dismissed = signaturePanel.start;
            placeSignature();
            event.preventDefault();
            event.stopImmediatePropagation();
            return;
        }
        if (event.isComposing || suggestionList.hidden || event.ctrlKey || event.metaKey || event.altKey) return;
        const { key, shiftKey } = event;
        if (key === 'ArrowUp' || key === 'ArrowDown') {
            selected = stepSelection(selected, suggestions.items.length, key);
            chosen = true;
            showSelection();
        } else if ((key === 'Tab' || key === 'Enter' && chosen) && !shiftKey) accept();
        else if (key === 'Escape') closeSuggestions();
        else return;
        event.preventDefault();
        event.stopImmediatePropagation();
    });
    input.addEventListener('keyup', event => {
        if (['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) closeSuggestions(); // the cursor has left the name
    });
    input.addEventListener('click', closeSuggestions);
    input.addEventListener('blur', closeSuggestions);
    addEventListener('resize', closeSuggestions);
    addEventListener('scroll', ({ target }) => {
        if (!suggestionList.hidden) place();
        else if (document.activeElement === input && !signaturePanel.holds(target)) placeSignature();
    }, true);
    input.addEventListener('input', infer);
    input.addEventListener('input', sync);
    input.addEventListener('input', () => suggest());
    input.addEventListener('input', showSignature);
    // The cursor moves without the text changing, by keys, the pointer or the page.
    document.addEventListener('selectionchange', () => document.activeElement === input && showSignature());
    input.addEventListener('focus', showSignature);
    input.addEventListener('blur', () => { signing++; hideSignature(); });
    runtime.subscribe(next => {
        signed = undefined; // a new session may define the name otherwise
        state = next;
    });
    paint();

    return {
        element,
        /** The box that the input and its colouring fill, for marks that move with the code. */
        layers: input.parentElement,
        input,
        /** Where a character of the text is on the page. */
        placeOf,
        popups,
        listOpen: () => !suggestionList.hidden,
        /** Has a function called whenever a popup opens, closes or moves. */
        onPopups: changed => void (popupsChanged = changed),
        sync,
        newLine,
        /** Puts other text in the place of the input's, as typing does, so that it can be undone. */
        replace,
        /** Resolves when the brackets for what has been typed are in, which they are a moment after it. */
        settled: () => pending,
        set,
        closeSuggestions,
        seed,
        show() {
            visible = true;
            highlight();
        },
    };
}
