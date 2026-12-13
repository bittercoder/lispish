// A runnable example: an editor, Reset, and what a run shows. It runs when it comes near the screen and again as it is edited, and Stop
// appears when a run takes a while. The page has only
//   <div class="lispish-example"><pre><code>(+ 1 2)</code></pre></div>
// which reads well without scripts, and mountExamples() makes each into an editor. All share one runtime, which is
// not loaded until an example comes near the screen or is used.
import { createRuntime } from './lispish-client.js';
import { createExampleRunner } from './example-runner.js';
import { create, createEditor } from './lispish-editor.js';

let shared;

/** The runtime that examples use unless they are given another. */
export const sharedRuntime = () => shared ??= createRuntime();

export function mountExamples(root = document, runtime = sharedRuntime()) {
    for (const element of root.querySelectorAll('.lispish-example')) mountExample(element, runtime);
}

export function mountExample(container, runtime = sharedRuntime()) {
    const original = container.querySelector('code').textContent.replace(/\n$/, '');
    const editor = createEditor(runtime, 'Lispish code');
    const { input } = editor;
    const stopButton = create('button', { type: 'button', class: 'lispish-stop' }, 'Stop');
    stopButton.hidden = true;
    const resetButton = create('button', { type: 'button', class: 'lispish-reset' }, 'Reset');
    const formatButton = create('button', { type: 'button', class: 'lispish-format' }, 'Format');
    const status = create('span', { class: 'lispish-status', role: 'status' });
    const output = create('pre', { class: 'lispish-output', 'aria-label': 'Output' });

    container.replaceChildren(
        editor.element,
        create('div', { class: 'lispish-toolbar' }, stopButton, formatButton, resetButton, status),
        output);
    container.classList.add('lispish-mounted');

    function show(kind, shown) {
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
            output.append(create('span', { class: `lispish-${kind}` }, shown + '\n'));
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
    // The code means the same afterwards, so there is no need to run it again.
    formatButton.addEventListener('click', () => editor.format());
    resetButton.addEventListener('click', () => {
        editor.set(original);
        runner.reset();
    });
    input.addEventListener('input', () => runner.edited());
    input.addEventListener('focus', () => runtime.start());
    input.addEventListener('keydown', event => {
        if (event.key === 'Enter' && (event.ctrlKey || event.metaKey)) {
            event.preventDefault();
            runner.run();
        }
    });

    editor.set(original);

    new IntersectionObserver((entries, observer) => {
        if (!entries.some(entry => entry.isIntersecting)) return;
        observer.disconnect();
        editor.show();
        runner.appeared();
    }, { rootMargin: '200px' }).observe(container);
}
