# In a terminal

The REPL draws a [displayable value](displayables.md) as an image in a terminal that supports the
[kitty graphics protocol](https://sw.kovidgoyal.net/kitty/graphics-protocol/): Kitty, Ghostty, WezTerm and Rex.

```text
lispish> (show-mermaid "graph TD; A-->B")
(the diagram, drawn as an image)
lispish> (graphics off)
graphics: off (off)
lispish> (show-mermaid "graph TD; A-->B")
graph TD; A-->B
```

Only the REPL draws. A script run with `lispish file.lsp` prints plain text.

## Turning graphics on and off

The REPL detects the terminal from `TERM_PROGRAM`, `TERM`, `KITTY_WINDOW_ID` or a variable beginning `REX_`. It draws
nothing inside tmux or screen, which don't pass images on, or when output is redirected.

Set the `LISPISH_GRAPHICS` environment variable to override detection, or use `(graphics kitty)`, `(graphics off)` or
`(graphics auto)` in the REPL. `kitty` draws even in an undetected terminal, but never to redirected output. `(graphics)`
prints the current setting.

## What draws each form

The REPL turns a form into a PNG, trying [images first](media-types.md#which-form-is-drawn):

| Form | Drawn by |
|---|---|
| `image/png` | the terminal |
| `image/jpeg`, `image/gif`, `image/webp` | `sips` (on macOS) or ImageMagick's `magick` |
| `image/svg+xml` | `rsvg-convert` or `resvg`, or the built-in drawer |
| `text/vnd.mermaid` | `mmdc`, from [mermaid-cli](https://github.com/mermaid-js/mermaid-cli) |

Install `rsvg-convert` or `resvg` if you show your own SVG. The built-in drawer handles the SVG that
[`flow/->svg`](flow-render.md) writes: basic shapes, paths made of lines and cubic curves, and text. Colours must be hex
codes, `black`, `white` or `none`, and only ASCII text is drawn. It can't draw style sheets, transforms, gradients or
images.

A tool gets 30 seconds, and its picture is kept, so showing it again doesn't run the tool. If nothing can draw a form,
you see the plain text, and once per session a hint of what to install.

## Size and placement

A picture is drawn under the command, with a two-column margin, and is never wider than the terminal. An SVG gets one
column for each 10 pixels of its width. PNGs and Mermaid diagrams that are too wide are scaled down by the terminal.

The REPL asks for the size of a character cell, to keep pictures sharp. If it can't find out, it assumes 20 by 40 pixels.

Showing a value with an [id](displayable-protocol.md#showing-a-value-while-a-program-runs) again deletes the earlier
image and draws the new one below.
