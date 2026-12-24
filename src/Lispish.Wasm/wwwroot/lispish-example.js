// A runnable example: an editor, what a run shows, and a bar below with Reset. It runs when it comes near
// the screen, again as it is edited, and with Ctrl+Enter, and Stop appears when a run takes a while. The page has only
//   <div class="lispish-example"><pre><code>(+ 1 2)</code></pre></div>
// which reads well without scripts, and mountExamples() makes each into an editor. All share one runtime, which is
// not loaded until an example comes near the screen or is used.
import { createRuntime } from './lispish-client.js';
import { createExampleRunner } from './example-runner.js';
import { create, createEditor, outputLine } from './lispish-editor.js';
import { spansOfParts } from './highlight.js';
import { followTheme, hydrate, registerDefaults, showRich } from './lispish-visuals.js';

registerDefaults();

let shared;

/** The runtime that examples use unless they are given another. */
export const sharedRuntime = () => shared ??= createRuntime();

export function mountExamples(root = document, runtime = sharedRuntime()) {
    followTheme(root);
    for (const element of root.querySelectorAll('.lispish-example')) mountExample(element, runtime);
}

export function mountExample(container, runtime = sharedRuntime()) {
    const code = container.querySelector('code');
    const original = code.textContent.replace(/\n$/, '');
    // The page may have been built with the code coloured and the output of a run, which stay until a run replaces them.
    const built = container.querySelector('.lispish-output');
    const coloured = spansOfParts([...code.childNodes].map(node =>
        [node.textContent, node.nodeType === 1 ? [...node.classList].find(name => name.startsWith('lispish-'))?.slice(8) ?? null : null]));
    const editor = createEditor(runtime, 'Lispish code');
    const { input } = editor;
    const stopButton = create('button', { type: 'button', class: 'lispish-stop' }, 'Stop');
    stopButton.hidden = true;
    const resetButton = create('button', { type: 'button', class: 'lispish-reset' }, 'Reset');
    const status = create('span', { class: 'lispish-status', role: 'status' });
    const output = create('pre', { class: 'lispish-output', 'aria-label': 'Output' }, ...built?.childNodes ?? []);

    container.replaceChildren(
        editor.element,
        output,
        create('div', { class: 'lispish-bar' }, status, stopButton, resetButton));
    container.classList.add('lispish-mounted');

    function show(kind, shown, spans) {
        if (kind === 'clear') {
            output.replaceChildren();
        } else if (kind === 'printed') {
            // Printed text comes in pieces, which are not lines.
            const last = output.lastChild;
            if (last?.className === 'lispish-printed') last.firstChild.appendData(shown);
            else output.append(create('span', { class: 'lispish-printed' }, shown));
        } else {
            const printed = output.lastChild?.className === 'lispish-printed' && output.lastChild.textContent;
            if (printed && !printed.endsWith('\n')) output.append('\n');
            if (kind === 'rich') showRich(output, spans, shown, () => outputLine(kind, shown, spans));
            else output.append(outputLine(kind, shown, spans, source => {
                editor.set(source);
                input.focus();
                changed();
                runner.edited();
            }));
        }
    }

    const runner = createExampleRunner(runtime, {
        source: () => input.value,
        status: text => status.textContent = text,
        stoppable: shown => stopButton.hidden = !shown,
        clear: () => output.replaceChildren(),
        show,
    });

    stopButton.addEventListener('click', () => {
        runner.stop();
        input.focus(); // the button is about to be gone
    });
    // There is nothing to reset to until the code has been changed.
    const changed = () => resetButton.disabled = input.value === original;
    resetButton.addEventListener('click', () => {
        editor.set(original);
        changed();
        runner.reset();
    });
    input.addEventListener('input', () => {
        // A fix was made of the code as it was, and would undo what has been typed since.
        for (const button of output.querySelectorAll('.lispish-fix')) button.remove();
        changed();
        runner.edited();
    });
    input.addEventListener('focus', () => runtime.start());
    input.addEventListener('keydown', event => {
        if (event.key === 'Enter' && (event.ctrlKey || event.metaKey)) {
            event.preventDefault();
            editor.settled().then(() => runner.run()); // after what was just typed has its brackets
        }
    });

    if (!coloured.length) editor.set(original);
    else editor.seed(original, coloured);
    changed();

    new IntersectionObserver((entries, observer) => {
        if (!entries.some(entry => entry.isIntersecting)) return;
        observer.disconnect();
        editor.show();
        hydrate(output);
        runner.appeared();
    }, { rootMargin: '200px' }).observe(container);
}
