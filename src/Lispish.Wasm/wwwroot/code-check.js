// What the checker finds in the Playground's program: marks under what is wrong, and a card, shown where the pointer
// is or on F1 at the cursor, with what is wrong there, the ways to put it right and what the name there is.
import { coded } from './doc-card.js';
import { create } from './dom.js';
import { segments, shiftSpans } from './highlight.js';

const checkPause = 400; // how long typing stops before the program is checked
const hoverPause = 150;
const leaveGrace = 300; // for the pointer to get from the mark to the card

// What is missing has no length, and is marked as one character.
const endOf = problem => problem.start + Math.max(problem.length, 1);

export function createCodeCheck(runtime, editor) {
    const { input } = editor;
    const marks = create('pre', { class: 'lispish-marks', 'aria-hidden': 'true' });
    editor.layers.insertBefore(marks, input);
    const card = create('div', { class: 'lispish-hover-card', role: 'tooltip', tabindex: '-1' });
    card.hidden = true;
    editor.element.append(card);

    let problems = [];
    let text = ''; // what the problems are placed in
    let fresh = false; // whether the problems are of the text as it is, as their fixes have to be
    let visible = false;
    let waiting, hovering, leaving;
    let asked = 0; // goes up with each request and each close of the card

    function paint() {
        const spans = [];
        const points = problems.map(p => [p.start, endOf(p), p.severity]);
        // Where marks cross, the worse one shows.
        const edges = [...new Set(points.flatMap(([from, to]) => [from, to]))].sort((a, b) => a - b);
        for (let i = 0; i + 1 < edges.length; i++) {
            const over = points.filter(([from, to]) => from <= edges[i] && to >= edges[i + 1]);
            if (!over.length) continue;
            const severity = over.some(p => p[2] === 'error') ? 'error' : 'warning';
            spans.push({ start: edges[i], length: edges[i + 1] - edges[i], class: severity });
        }

        // The space is what is marked where something is missing at the end.
        marks.replaceChildren(...segments(`${text} `, spans).map(([part, severity]) =>
            severity ? create('span', { class: 'lispish-problem-mark', 'data-severity': severity }, part) : part));
    }

    // One check at a time, so that they don't pile up ahead of what else the editor asks.
    let checking = false;
    async function check() {
        if (checking || !visible || fresh) return;
        checking = true;
        let source;
        do {
            source = input.value;
            let found;
            try {
                found = await runtime.check(source);
            } catch {
                break; // stopped, or the runtime has gone: it is asked again after the next edit
            }

            if (input.value === source) {
                problems = found;
                text = source;
                fresh = true;
                paint();
            }
        } while (input.value !== source);
        checking = false;
    }

    function stay() {
        clearTimeout(hovering);
        clearTimeout(leaving);
    }

    function close() {
        stay();
        asked++;
        // Hiding what has the focus would lose it.
        if (card.contains(document.activeElement)) input.focus({ preventScroll: true });
        card.hidden = true;
    }

    function changed() {
        if (input.value === text) return;
        close();
        problems = shiftSpans(problems, text, input.value);
        text = input.value;
        paint();
        fresh = false;
        clearTimeout(waiting);
        waiting = setTimeout(check, checkPause);
    }

    // The offset of the character under a point of the page, or undefined if there is none there.
    function offsetAt(x, y) {
        const walker = document.createTreeWalker(marks, NodeFilter.SHOW_TEXT);
        const range = document.createRange();
        const under = () => [...range.getClientRects()].some(r => x >= r.left && x < r.right && y >= r.top && y < r.bottom);
        let at = 0;
        for (let node = walker.nextNode(); node; node = walker.nextNode()) {
            range.selectNodeContents(node);
            if (under()) {
                for (let i = 0; i < node.data.length; i++) {
                    range.setStart(node, i);
                    range.setEnd(node, i + 1);
                    if (under()) return at + i <= input.value.length ? at + i : undefined;
                }
            }
            at += node.data.length;
        }
    }

    async function showAtCursor() {
        let offset = input.selectionStart;
        // A cursor just after a name is about that name.
        if (offset > 0 && /^[\s)\]}]?$/.test(input.value.charAt(offset))) offset--;
        const rect = editor.placeOf(offset);
        await show(pointed = offset, rect.left + 16, rect.top + rect.height / 2);
        if (!card.hidden && document.activeElement === input) card.focus({ preventScroll: true });
    }

    // The text of a hover, which is Markdown: fenced blocks of code, and paragraphs that may have code in them.
    const prose = markdown => markdown.split(/```\w*\n([\s\S]*?)\n```/).flatMap((part, i) => i % 2
        ? [coded(runtime.highlight, 'pre', 'lispish-hover-code', part)]
        : part.split('\n\n').filter(p => p.trim()).map(p => create('p', {},
            ...p.trim().split(/`([^`]+)`/).map((piece, j) => j % 2 ? create('code', {}, piece) : piece))));

    // Names are quoted or in backticks, or follow "Did you mean".
    const marked = text => text.split(/'([^'\s]+)'|`([^`]+)`|(?<=Did you mean )([^\s?]+)(?=\?)/)
        .flatMap((piece, i) => !piece ? [] : i % 4 ? [create('code', {}, piece)] : [piece]);

    // Rows where there are both to compare, and otherwise the one under the sentence that introduces it.
    function comparison({ expected, expectedIntro, actual, actualIntro }) {
        const code = value => coded(runtime.highlight, value.includes('\n') ? 'pre' : 'code', 'lispish-problem-code', value);
        if (expected && actual) {
            return [create('dl', {},
                create('dt', {}, 'Given'), create('dd', {}, code(actual)),
                create('dt', {}, 'Wanted'), create('dd', {}, code(expected)))];
        }

        return [[expectedIntro, expected], [actualIntro, actual]]
            .filter(([, value]) => value)
            .flatMap(([intro, value]) => [create('p', {}, ...marked(intro)), create('pre', {}, code(value))]);
    }

    // Setting a selection does not scroll to it, in the editor or on the page.
    function reveal(offset) {
        const scroller = editor.element;
        const box = scroller.getBoundingClientRect();
        let at = editor.placeOf(offset);
        if (at.top < box.top || at.bottom > box.bottom) {
            scroller.scrollTop += at.top - box.top - box.height / 3;
            at = editor.placeOf(offset);
        }
        if (at.top < 0 || at.bottom > innerHeight) scrollBy(0, at.top - innerHeight / 3);
    }

    // A button that selects, in the program, the place that is said.
    function placeLink({ start, length, message }) {
        const line = text.slice(0, start).split('\n').length;
        const link = create('button', { type: 'button', class: 'lispish-problem-place' },
            ...marked(message), `, line ${line}`);
        link.addEventListener('click', () => {
            close();
            input.focus();
            input.setSelectionRange(start, start + length);
            reveal(start);
        });
        return link;
    }

    function problemPart(problem) {
        const fixes = fresh ? problem.fixes : [];
        return create('div', { class: 'lispish-problem', 'data-severity': problem.severity },
            create('div', { class: 'lispish-problem-head' },
                create('span', { class: `lispish-kind-badge lispish-problem-badge-${problem.severity}` }, problem.severity),
                create('span', { class: 'lispish-kind-badge-note' }, problem.title)),
            create('p', { class: 'lispish-problem-headline' }, ...marked(problem.headline)),
            ...problem.text ? problem.text.split('\n\n').map(p => create('p', {}, ...marked(p))) : [],
            ...comparison(problem),
            ...problem.hint ? [create('p', { class: 'lispish-problem-hint' }, ...marked(problem.hint))] : [],
            ...fresh ? (problem.related ?? []).map(placeLink) : [],
            ...fixes.map(fix => {
                const button = create('button', { type: 'button', class: 'lispish-fix' },
                    fixes.length === 1 ? 'Apply fix' : `Apply: ${fix.title}`);
                button.title = fix.title;
                button.addEventListener('click', () => {
                    close();
                    editor.replace(fix.source);
                });
                return button;
            }));
    }

    async function show(offset, x, y) {
        const mine = ++asked;
        const source = input.value;
        const here = problems.filter(p => offset >= p.start && offset < endOf(p));
        let hover = null;
        try {
            hover = await runtime.hover(source, offset);
        } catch {
            // the runtime has gone: there are still the problems
        }

        if (mine !== asked || input.value !== source) return;
        if (!here.length && !hover) return void (card.hidden = true);
        card.replaceChildren(
            ...here.map(problemPart),
            ...hover ? [create('div', { class: 'lispish-hover-doc' }, ...prose(hover.markdown))] : []);
        card.hidden = false;
        card.scrollTop = 0;
        // Under the line that is pointed at, or over it if there is not room below.
        const line = parseFloat(getComputedStyle(input).lineHeight);
        card.style.left = `${Math.max(8, Math.min(x - 16, innerWidth - card.offsetWidth - 8))}px`;
        const below = y + line / 2 + 2;
        card.style.top = `${below + card.offsetHeight < innerHeight ? below : Math.max(8, y - line / 2 - 2 - card.offsetHeight)}px`;
    }

    let pointed; // the offset that the card is of or is about to be
    function point({ clientX, clientY, buttons }) {
        if (buttons) return;
        stay();
        // Where the character is, is only looked for once the pointer rests, as it is dear to find.
        hovering = setTimeout(() => {
            const offset = offsetAt(clientX, clientY);
            if (offset === undefined) return leave();
            if (offset !== pointed || card.hidden) show(pointed = offset, clientX, clientY);
        }, hoverPause);
    }

    function leave() {
        stay();
        if (card.contains(document.activeElement)) return;
        leaving = setTimeout(close, leaveGrace);
    }

    input.addEventListener('mousemove', point);
    input.addEventListener('mouseleave', leave);
    card.addEventListener('mouseenter', stay);
    card.addEventListener('mouseleave', leave);
    input.addEventListener('input', changed);
    input.addEventListener('keydown', event => {
        close();
        if (event.key !== 'F1' || event.ctrlKey || event.metaKey || event.altKey || event.shiftKey) return;
        event.preventDefault();
        showAtCursor();
    });
    card.addEventListener('keydown', event => {
        if (event.key !== 'Escape') return;
        close();
    });
    card.addEventListener('focusout', ({ relatedTarget }) => {
        if (!card.contains(relatedTarget)) close();
    });
    addEventListener('scroll', ({ target }) => {
        if (!card.contains(target)) close();
    }, true);

    return {
        /** Takes in text that has been put in the input without its being told. */
        changed,
        show() {
            visible = true;
            check();
        },
    };
}
