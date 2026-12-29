// The dialog of further examples, a card for each.
import { button, create } from './lispish-editor.js';
import { createDialog } from './playground-dialog.js';
import { library } from './playground-library.js';

export function exampleIcon(path) {
    const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    svg.setAttribute('viewBox', '0 0 24 24');
    svg.setAttribute('class', 'lispish-example-icon');
    svg.setAttribute('aria-hidden', 'true');
    const drawn = document.createElementNS(svg.namespaceURI, 'path');
    drawn.setAttribute('d', path);
    svg.append(drawn);
    return svg;
}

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
