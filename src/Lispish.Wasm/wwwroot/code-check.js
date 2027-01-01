// What the checker finds in the Playground's program: marks under what is wrong, and a card, shown where the pointer
// is, with what is wrong there, the ways to put it right and what the name there is.
import { coded } from './doc-card.js';
import { create } from './dom.js';
import { segments, shiftSpans } from './highlight.js';

const checkPause = 400; // how long typing stops before the program is checked
const hoverPause = 150;
const leaveGrace = 300; // for the pointer to get from the mark to the card

export function createCodeCheck(runtime, editor) {
    const { input } = editor;
    const marks = create('pre', { class: 'lispish-marks', 'aria-hidden': 'true' });
    editor.layers.insertBefore(marks, input);
    const card = create('div', { class: 'lispish-hover-card', role: 'tooltip' });
    card.hidden = true;
    editor.element.append(card);

    let problems = [];
    let text = ''; // what the problems are placed in
    let checked; // the text that was last checked, which alone the fixes are of
    let visible = false;
    let waiting, hovering, leaving;
    let asked = 0; // goes up with each request and each close of the card

    function paint() {
        const spans = [];
        const points = problems.map(p => [p.start, p.start + Math.max(p.length, 1), p.severity]);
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

    async function check() {
        const source = input.value;
        if (!visible || source === checked) return;
        let found;
        try {
            found = await runtime.check(source);
        } catch {
            return; // stopped, or the runtime has gone: it is asked again after the next edit
        }

        if (input.value !== source) return;
        problems = found;
        text = checked = source;
        paint();
    }

    function close() {
        clearTimeout(hovering);
        clearTimeout(leaving);
        asked++;
        card.hidden = true;
    }

    function changed() {
        if (input.value === text) return;
        close();
        // Each keeps what is said of it until the next check.
        problems = problems.flatMap(problem =>
            shiftSpans([problem], text, input.value).map(({ start, length }) => ({ ...problem, start, length })));
        text = input.value;
        paint();
        checked = undefined;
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

    // The text of a hover, which is Markdown: fenced blocks of code, and paragraphs that may have code in them.
    const prose = markdown => markdown.split(/```\w*\n([\s\S]*?)\n```/).flatMap((part, i) => i % 2
        ? [coded(runtime.highlight, 'pre', 'lispish-hover-code', part)]
        : part.split('\n\n').filter(p => p.trim()).map(p => create('p', {},
            ...p.trim().split(/`([^`]+)`/).map((piece, j) => j % 2 ? create('code', {}, piece) : piece))));

    function problemPart(problem) {
        const fixes = checked === input.value ? problem.fixes : [];
        return create('div', { class: 'lispish-problem', 'data-severity': problem.severity },
            create('p', { class: 'lispish-problem-message' }, problem.message),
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
        const here = problems.filter(p => offset >= p.start && offset < p.start + Math.max(p.length, 1));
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
        clearTimeout(leaving);
        const offset = offsetAt(clientX, clientY);
        if (offset === pointed && !card.hidden) return;
        clearTimeout(hovering);
        pointed = offset;
        if (offset === undefined) return leave();
        hovering = setTimeout(() => show(offset, clientX, clientY), hoverPause);
    }

    function leave() {
        clearTimeout(hovering);
        clearTimeout(leaving);
        leaving = setTimeout(close, leaveGrace);
    }

    input.addEventListener('mousemove', point);
    input.addEventListener('mouseleave', leave);
    card.addEventListener('mouseenter', () => {
        clearTimeout(hovering);
        clearTimeout(leaving);
    });
    card.addEventListener('mouseleave', leave);
    input.addEventListener('input', changed);
    input.addEventListener('keydown', close);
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
