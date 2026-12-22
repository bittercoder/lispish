# In the browser

A page, such as this site, the playground and the web REPL, draws a bundle with a *renderer*: a function that gives a
node for the data of a media type. Which one to use is found by the media type in a registry, and an output with no
renderer, or one whose drawing fails, shows its plain text, so that an output is never lost. An output with an id replaces
the earlier one with that id in the same output pane.

Each thing a run shows reaches the host as an output of a kind: printed text, a value, an error, a request to clear,
or, for a displayable value, a rich output. A rich output has its plain text, its bundle, the media type that is best
drawn (the first that is not `text/plain`) and the id, if there is one. The forms come in the order of their names after the
plain text, but with the images last, so that a page draws the Mermaid of a flow, which it can restyle, and not its SVG. A host that does not know the media type shows
the plain text.

## What is drawn

The registry of renderers is `lispish-visuals.js`, which draws:

* `text/vnd.mermaid`, with Mermaid. A copy of it is part of the site, and is loaded when there is a diagram to draw,
  never from elsewhere. It draws with its `strict` security level, so that a diagram cannot add scripts or links.
* `image/svg+xml`, after removing scripts, foreign content, event handlers and addresses outside the picture.
* `image/png`, `image/jpeg`, `image/gif` and `image/webp`, as a picture from the base64 of the bundle. Anything in the
  data that is not base64 is refused.
* `text/html`, after removing what could run or fetch. See below.
* `application/json`, as a tree whose branches open, drawn from text, so nothing in the data is read as markup.
* `application/x-lispish-table`, a table of text from JSON of the form `{"columns": [...], "rows": [[...]]}`.

## What is removed from HTML

HTML is parsed in a document in which nothing runs, and then what could run or load is taken out of it:

* elements that run or load other pages: `script`, `iframe`, `object`, `embed`, `frame`, `form`, `link`, `meta`, `base`,
  `style`, `audio`, `video` and the SVG elements that can fetch or run (`foreignObject`, `use`, `animate`);
* every attribute that begins `on`, `background`, and any whose value has `javascript:` or a `url()` that leaves the page;
* a `style` that is not written plainly: one with an escape (`\`), an at-rule, or any function other than `rgb`, `rgba`,
  `hsl`, `hsla`, `calc`, `var`, `min`, `max` and `clamp`, so that `url()`, `image-set()` and `expression()` all go;
* a `href` that is not `http:`, `https:`, `mailto:` or an anchor on the page, and a `src` that is not an inline PNG, JPEG,
  GIF or WebP picture. A link that is left is opened with `rel="noopener noreferrer"`, and `target` is removed.

What is left, with the text between the elements, is shown in a box of its own, so a page that is shown cannot run code or tell anyone that it was read. A
picture can still be shown in HTML, by writing it inline: `(show-html (str "<img src='data:image/png;base64," data "'>"))`.

## Adding a renderer

A page that wants another type registers a function for it before the output is drawn:

```js
import { registerRenderer } from './lispish-visuals.js';

registerRenderer('text/x-csv', {
    label: 'Spreadsheet',                                   // what a screen reader says
    render(payload, { theme }) { /* a node, or a promise of one */ },
});
```

A renderer that throws leaves the plain text in place, with the error as its tooltip.
