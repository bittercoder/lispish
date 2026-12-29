// The dialog of further examples, a card for each.
import { button, create } from './lispish-editor.js';
import { createDialog } from './playground-dialog.js';
import { library } from './playground-library.js';

/** The drawing of an icon file, which is the site's own and so can be read as markup. */
export const exampleIcon = svg => {
    const element = create('span', { class: 'lispish-example-icon', 'aria-hidden': 'true' });
    element.innerHTML = svg;
    return element;
};

export function createExamples(onChoose) {
    const dialog = createDialog('lispish-examples');

    function card(example, current) {
        const element = button('', { class: 'lispish-example-card', 'aria-current': String(example === current) }, () => {
            dialog.element.close();
            onChoose(example);
        });
        element.append(exampleIcon(example.icon), create('span', {},
            create('strong', {}, example.name), create('small', {}, example.blurb)));
        return element;
    }

    return {
        element: dialog.element,
        open: current => dialog.open('More examples', ...library.map(({ topic, examples }) => create('section', {},
            create('h3', {}, topic),
            create('div', { class: 'lispish-example-grid' }, ...examples.map(each => card(each, current)))))),
    };
}
