// The Playground's editor: the shared one, with line numbers that take breakpoints and a mark on the line that the
// debugger is at.
import { createCodeCheck } from './code-check.js';
import { create, createEditor } from './lispish-editor.js';

export function createCodeView(runtime, { onEdit, onBreakpoint }) {
    const editor = createEditor(runtime, 'Lispish program');
    const { input } = editor;
    const check = createCodeCheck(runtime, editor);
    const gutter = create('div', { class: 'lispish-gutter' });
    const note = create('span', { class: 'lispish-line-note' });
    const mark = create('div', { class: 'lispish-line-mark', 'aria-hidden': 'true' }, note);
    mark.hidden = true;
    editor.layers.append(mark);
    const element = create('div', { class: 'lispish-code' }, gutter, editor.element);
    const breakpoints = new Set();

    function number() {
        const lines = input.value.split('\n').length;
        while (gutter.childElementCount > lines) gutter.lastChild.remove();
        while (gutter.childElementCount < lines) {
            const line = gutter.childElementCount + 1;
            const button = create('button', { type: 'button' }, String(line));
            button.addEventListener('click', () => toggle(line));
            gutter.append(button);
        }
        for (const line of breakpoints) if (line > lines) breakpoints.delete(line);
        [...gutter.children].forEach((button, i) => {
            button.setAttribute('aria-pressed', String(breakpoints.has(i + 1)));
            button.setAttribute('aria-label', `Breakpoint on line ${i + 1}`);
        });
    }

    function toggle(line) {
        if (!breakpoints.delete(line)) breakpoints.add(line);
        number();
        onBreakpoint();
    }

    input.addEventListener('input', () => {
        number();
        onEdit();
    });

    return {
        element,
        editor,
        check,
        input,
        breakpoints,
        toggleAtCursor: () => toggle(input.value.slice(0, input.selectionStart).split('\n').length),
        set(code) {
            editor.set(code);
            number();
            check.changed();
        },
        /** Marks a line as where the program is, with a few words after its code; no line removes the mark. */
        highlight(line, words = '') {
            mark.hidden = !line;
            if (!line) return;
            mark.style.setProperty('--line', line - 1);
            note.style.setProperty('--column', (input.value.split('\n')[line - 1] ?? '').length);
            note.textContent = words;
            note.hidden = !words;
        },
    };
}
