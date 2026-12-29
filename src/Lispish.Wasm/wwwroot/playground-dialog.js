// A dialog of the Playground, with a title and a button that closes it.
import { button, create } from './lispish-editor.js';

export function createDialog(name) {
    const title = create('h2', { id: `${name}-title` });
    const body = create('div', { class: 'lispish-dialog-body' });
    const element = create('dialog', { class: `lispish-dialog ${name}`, 'aria-labelledby': title.id },
        create('div', { class: 'lispish-dialog-head' }, title, button('Close', {}, () => element.close())),
        body);
    // A click on the backdrop is reported as one on the dialog itself, which its contents otherwise cover.
    element.addEventListener('click', event => {
        if (event.target === element) element.close();
    });

    function open(heading, ...contents) {
        title.textContent = heading;
        body.replaceChildren(...contents);
        element.showModal();
        body.scrollTop = 0;
    }

    return { element, open };
}
