// What the editor and its popups build the page with.

export function create(tag, attributes, ...children) {
    const element = document.createElement(tag);
    for (const [name, value] of Object.entries(attributes)) element.setAttribute(name, value);
    element.append(...children);
    return element;
}

/** Pairs of a part and its class as nodes: a span in the class's colour, or the part itself where there is none. */
export const colouredNodes = parts => parts.map(([part, name]) => name ? create('span', { class: `lispish-${name}` }, part) : part);
