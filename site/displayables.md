# Showing more than text

A value can be shown as something other than the text that prints it: a diagram, a picture, a table, a page of HTML.
What it is shown as is a *bundle*, a map from a media type, such as `text/html` or `image/png`, to a string. The bundle
always has `text/plain`, the text that is shown where nothing can draw the other forms. A host draws the form that it can:
a browser draws a diagram, a picture or a page, and a terminal that can show images draws pictures. Any other shows the
plain text, so nothing is ever lost.

`show-mermaid` makes a value that is a [Mermaid](https://mermaid.js.org) diagram. Its plain text is the diagram's
source:

```lisp
(show-mermaid "graph LR; Source-->Reader; Reader-->Evaluator; Evaluator-->Output")
;=> graph LR; Source-->Reader; Reader-->Evaluator; Evaluator-->Output
;mermaid> graph LR; Source-->Reader; Reader-->Evaluator; Evaluator-->Output
```

On this page the example is drawn as the diagram, in the colours of the theme, and drawn again when the theme is
changed. The `;=>` line shows the plain text, which is what the REPL in a terminal shows; `;mermaid>` is the diagram's
source as the bundle holds it (`;as text/html>` and the like say the same of any media type).

`display` makes one of any media type; the data is its plain text too.

```lisp
(display "text/html" "<b>bold</b>")
;=> <b>bold</b>
```

## Reading order

1. [The Displayable protocol](displayable-protocol.md): what makes a value displayable, the rules for a bundle, values
   that are plain data, and replacing what was shown.
2. [Media types](media-types.md): every type that is drawn, where, and what happens where it is not.
3. [Show forms](show-forms.md): `show-html`, `show-svg`, `show-image`, `show-json`, `show-table` and `show-mermaid`.
4. [Images and binary data](images.md): bytes, base64 and the pictures of .NET libraries.
5. [In the browser](displayables-browser.md): how a page draws each type, what it removes from HTML, and how to add a renderer.
6. [In a terminal](displayables-terminal.md): kitty graphics, and what draws diagrams and pictures there.
7. [Tutorial: writing your own displayable](displayables-tutorial.md): a type that shows itself as a table and a chart.
