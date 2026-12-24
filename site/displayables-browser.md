# In the browser

A browser page, such as this site or the web REPL, draws a [bundle](displayables.md#bundles) with a *renderer*: a
JavaScript function for one media type.

```lisp
(show-html "<p>Drawn by the <code>text/html</code> renderer</p>")
;as text/html> <p>Drawn by the <code>text/html</code> renderer</p>
```

The page shows the plain text if there's no renderer for the [form it picks](media-types.md#which-form-is-drawn), or if
drawing fails. An output with the same [id](displayable-protocol.md#showing-a-value-while-a-program-runs) as an earlier
one replaces it.

## Built-in renderers

`lispish-visuals.js` draws these:

- `text/vnd.mermaid`: with a copy of Mermaid that's part of the site, loaded when there's a diagram. Its `strict`
  security level stops a diagram adding scripts or links.
- `image/svg+xml`: after removing scripts, event handlers, links, and `style`, `use`, `image` and `foreignObject`
  elements.
- `image/png`, `image/jpeg`, `image/gif` and `image/webp`: as a picture. Data that isn't base64 is refused.
- `text/html`: after the removals below.
- `application/json`: as a tree, with the first two levels open.
- `application/x-lispish-table`: as a table that sorts, with a heading that stays in view.

## What is removed from HTML

The HTML is parsed where nothing runs, then cleaned. These elements are removed:

- `script`, `style`, `iframe`, `frame`, `frameset`, `object`, `embed`, `applet`
- `form`, `link`, `meta`, `base`, `template`, `noscript`, `audio`, `video`
- the SVG elements `foreignObject`, `use`, `image`, `set` and the `animate` elements

These attributes are removed:

- any that begins `on`, and `target`, `srcset`, `action`, `formaction`, `poster`, `ping`, `srcdoc`, `xlink:href` and
  `background`
- an `href` other than `http:`, `https:`, `mailto:` or an `#anchor`
- a `src` other than an inline PNG, JPEG, GIF or WebP, or an `#anchor`
- a `style` with `\`, `@`, or any function but `rgb`, `rgba`, `hsl`, `hsla`, `calc`, `var`, `min`, `max` and `clamp`
- any other with `javascript:`, `expression(` or a `url()` that leaves the page

A link that remains gets `rel="noopener noreferrer"`. So the HTML can't run code or fetch anything by itself. To include
a picture, inline it: `<img src='data:image/png;base64,...'>`.

## Adding a renderer

Register a function for a media type before the output is drawn:

```js
import { registerRenderer } from './lispish-visuals.js';

registerRenderer('text/x-csv', {
    label: 'Spreadsheet',                                   // what a screen reader says
    render(payload, { theme }) { /* a node, or a promise of one */ },
});
```

If `render` throws, the plain text stays, with the error as its tooltip.
