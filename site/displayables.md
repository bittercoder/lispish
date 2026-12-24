# Showing more than text

A *displayable* value can be shown as a diagram, a picture, a table or a page of HTML, as well as text. `show-mermaid`
makes one that is a [Mermaid](https://mermaid.js.org) diagram:

```lisp
(show-mermaid "graph LR; Source-->Reader; Reader-->Evaluator; Evaluator-->Output")
;=> graph LR; Source-->Reader; Reader-->Evaluator; Evaluator-->Output
;mermaid> graph LR; Source-->Reader; Reader-->Evaluator; Evaluator-->Output
```

This page draws the diagram. The `;=>` line is the *plain text*, which is what you see where nothing can draw it. The
`;mermaid>` line is the Mermaid source that gets drawn.

## Bundles

A displayable value has a *bundle*: a map from a *media type*, such as `text/html` or `image/png`, to a string. Every
bundle has `text/plain`. A *host*, such as a browser page or the terminal REPL, draws a form it supports, or else shows
the plain text.

`display` makes a displayable value from any media type and its data. The data is also the plain text.

```lisp
(display "text/html" "<b>bold</b>")
;=> <b>bold</b>
;as text/html> <b>bold</b>
```

## Where to go next

- [Show forms](show-forms.md): HTML, SVG, pictures and JSON.
- [Showing a frame](frames-showing.md): tables of data.
- [The Displayable protocol](displayable-protocol.md): make your own types displayable.
- [Media types](media-types.md): what each host draws.
- [Images and binary data](images.md): bytes, base64 and .NET pictures.
- [In the browser](displayables-browser.md) and [in a terminal](displayables-terminal.md): how each host draws.
- [Tutorial](displayables-tutorial.md): a type that shows itself as a table and a chart.
