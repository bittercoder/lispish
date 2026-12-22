# In a terminal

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
scale of the cells, whatever its width), are scaled by the terminal to the columns it has when they are wider than it. A picture has a blank line above it and a margin of two columns at its left, so that it does not touch the command it answers, and it is scaled to what is left of the width of the terminal. The next output follows below the image. A bundle is drawn from the first form that can be
made into a PNG, the images before the forms they were drawn from (so that a flow is drawn from its SVG and not from its
Mermaid, which needs `mmdc`):

* `image/png`, whose data is the PNG in base64, is drawn as it is.
* `image/jpeg`, `image/gif` and `image/webp` are made into a PNG by `sips`, which macOS has, or by ImageMagick's
  `magick` (its first frame, for a GIF). Without either, the plain text is shown, with a hint.
* `image/svg+xml` is made into a PNG by `rsvg-convert` or `resvg` if either is on the path, which draw any SVG with the
  fonts of the machine; installing one (`brew install librsvg`) is recommended. Without one the REPL draws it itself, with
  no tool, if it is a document that [`flow/->svg`](flow-render.md) could have written: rectangles, circles, polygons, paths
  of lines and cubic curves, and text, with colours written as hex digits on each element. Text is drawn anti-aliased in
  Roboto, whose outlines for ASCII are built in (anything else is a question mark). A picture that uses more (a style
  sheet, a transform, a gradient, an image) needs one of the tools.
* `text/vnd.mermaid` is made into a PNG by `mmdc`, the command of
  [mermaid-cli](https://github.com/mermaid-js/mermaid-cli), if it is on the path, at the scale of the cells.

The tools are run with a time limit and their results are kept, so showing the same diagram again does not run them
again. Where nothing can draw a form, the plain text is shown, with a hint, once, of what to install, with the commands of
the package manager that is usual where the REPL is run: on macOS `brew install librsvg` for `rsvg-convert`, on Windows
`scoop install resvg` or `winget install linebender.resvg`, and everywhere `npm install -g @mermaid-js/mermaid-cli` for
`mmdc`. A display with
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
