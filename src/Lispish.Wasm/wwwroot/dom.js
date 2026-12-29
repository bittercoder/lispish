// What the editor and its popups build the page with.

export function create(tag, attributes, ...children) {
    const element = document.createElement(tag);
    for (const [name, value] of Object.entries(attributes)) element.setAttribute(name, value);
    element.append(...children);
    return element;
}

export function createSvg(tag, attributes) {
    const element = document.createElementNS('http://www.w3.org/2000/svg', tag);
    for (const [name, value] of Object.entries(attributes)) element.setAttribute(name, value);
    return element;
}

/** A click on a dialog's backdrop is reported as one on the dialog itself, which its contents otherwise cover. */
export function closeOnBackdrop(dialog) {
    dialog.addEventListener('click', event => {
        if (event.target === dialog) dialog.close();
    });
}

/** Pairs of a part and its class as nodes: a span in the class's colour, or the part itself where there is none. */
export const colouredNodes = parts => parts.map(([part, name]) => name ? create('span', { class: `lispish-${name}` }, part) : part);
