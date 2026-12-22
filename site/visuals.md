# Showing more than text

A value can be shown as something other than the text that prints it, such as a diagram. What it is shown as is a
*bundle*: a map from a media type, such as `text/vnd.mermaid` or `text/html`, to a string. The bundle always has
`text/plain`, the text that is shown where nothing can draw the other forms. A terminal that can draw images draws
them (see [In a terminal](#in-a-terminal)); any other shows only the plain text.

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

## Values that can be displayed

A type is displayable if it has a method for `display-bundle` of the `Displayable` protocol, which gives the bundle.
It must have `text/plain`, and every media type and what it holds must be a string.

```lisp
(defrecord point (x y))

(extend point Displayable
  (display-bundle (p)
    {"text/plain" (str "(" (point-x p) ", " (point-y p) ")")
     "text/html" (str "<b>" (point-x p) "</b>, <b>" (point-y p) "</b>")}))

(point 1 2)
;=> (1, 2)
(satisfies? Displayable (point 1 2))
;=> true
```

A bundle that lacks `text/plain` is an error when the value is shown:

```lisp
(defrecord bare ())

(extend bare Displayable
  (display-bundle (b) {"text/html" "<i>bare</i>"}))

(bare)
;error> display-bundle must give a map with text/plain as a string
```

## Replacing what was shown

`update-display` gives a displayable value an id. A host that is told of a display with an id that it has shown before
replaces the earlier one, as a live view needs to change.

```lisp
(update-display "graph" (show-mermaid "graph TD; A-->B"))
;=> graph TD; A-->B
```

## What draws it

Each thing a run shows reaches the host as an output of a kind: printed text, a value, an error, a request to clear,
or, for a displayable value, a rich output. A rich output has its plain text, its bundle, the media type that is best
drawn (the first that is not `text/plain`) and the id, if there is one. The forms come in the order of their names after the
plain text, but with the images last, so that a page draws the Mermaid of a flow, which it can restyle, and not its SVG. A host that does not know the media type shows
the plain text.

In the browser, what draws a media type is found in a registry of renderers (`lispish-visuals.js`), which draws:

* `text/vnd.mermaid`, with Mermaid. A copy of it is part of the site, and is loaded when there is a diagram to draw,
  never from elsewhere. It draws with its `strict` security level, so that a diagram cannot add scripts or links.
* `image/svg+xml`, after removing scripts, foreign content, event handlers and addresses outside the picture.
* `application/x-lispish-table`, a table of text from JSON of the form `{"columns": [...], "rows": [[...]]}`.

Where there is no renderer for a media type, or drawing fails, the payload is shown as the text it is, so that an
output is never lost. An output with an id replaces the earlier one with that id in the same output pane.

## In a terminal

The REPL draws a displayable value as an image where the terminal supports the
[kitty graphics protocol](https://sw.kovidgoyal.net/kitty/graphics-protocol/): Kitty, Ghostty, WezTerm and Rex. It
looks for them in the environment (`TERM_PROGRAM`, `TERM`, `KITTY_WINDOW_ID`, or a variable that begins `REX_`), and
draws nothing when output is redirected or when it runs inside tmux or screen, which do not pass the images on.

Pictures are drawn at the pixels the terminal really has, so that text stays sharp. The REPL finds the size of a cell
from the window (the pixel size the terminal reports with `TIOCGWINSZ`), else by asking the terminal (`CSI 16 t`, then
`CSI 14 t` for the text area), else it assumes the cells of a screen at twice the density, 20 by 40 pixels. An SVG is
given a column for each 10 of its pixels, but no more than the terminal has, and is drawn at exactly that many columns
of pixels: a picture that is too wide is made smaller by the program that draws it, never by the terminal, and one that
fits is shown without the terminal scaling it at all. A PNG you give, and a Mermaid diagram (which `mmdc` draws at the
scale of the cells, whatever its width), are scaled by the terminal to the columns it has when they are wider than it. The next output follows below the image. A bundle is drawn from the first form that can be
made into a PNG, the images before the forms they were drawn from (so that a flow is drawn from its SVG and not from its
Mermaid, which needs `mmdc`):

* `image/png`, whose data is the PNG in base64, is drawn as it is.
* `image/svg+xml` is made into a PNG by `rsvg-convert` or `resvg` if either is on the path, which draw any SVG with the
  fonts of the machine; installing one (`brew install librsvg`) is recommended. Without one the REPL draws it itself, with
  no tool, if it is a document that [`flow/->svg`](flow-render.md) could have written: rectangles, circles, polygons, paths
  of lines and cubic curves, and text, with colours written as hex digits on each element. Text is drawn anti-aliased in
  Roboto, whose outlines for ASCII are built in (anything else is a question mark). A picture that uses more (a style
  sheet, a transform, a gradient, an image) needs one of the tools.
* `text/vnd.mermaid` is made into a PNG by `mmdc`, the command of
  [mermaid-cli](https://github.com/mermaid-js/mermaid-cli), if it is on the path, at the scale of the cells.

The tools are run with a time limit and their results are kept, so showing the same diagram again does not run them
again. Where nothing can draw a form, the plain text is shown, with a hint, once, of what to install. A display with
an id (see `update-display`) deletes the image it drew before and draws the new one below.

Two switches override what is detected. The environment variable `LISPISH_GRAPHICS` is `kitty` to draw regardless of
what the environment says (but never to redirected output), `off` to never draw, or `auto`. The REPL command
`(graphics kitty)`, `(graphics off)` or `(graphics auto)` changes it while running, and `(graphics)` says what it is.

```text
lispish> (show-mermaid "graph TD; A-->B")
(the diagram, drawn as an image)
lispish> (graphics off)
graphics: off (off)
lispish> (show-mermaid "graph TD; A-->B")
graph TD; A-->B
```
