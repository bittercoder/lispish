# Media types

A bundle ([the Displayable protocol](displayable-protocol.md)) holds each form of a value under a media type. This is
every type that is drawn, by whom, and what is shown by a host that cannot draw it. Every host can show `text/plain`, so
a value always has something to show.

| Media type | What the data is | In a browser | In a kitty terminal | Made by |
|---|---|---|---|---|
| `text/plain` | the text of the value | as text | as text | every bundle has it |
| `text/html` | HTML | drawn, with what could run or fetch removed | plain text | `show-html` |
| `text/vnd.mermaid` | a [Mermaid](https://mermaid.js.org) diagram | drawn | drawn, if `mmdc` is installed | `show-mermaid`, flow graphs |
| `image/svg+xml` | an SVG document | drawn, with what could run or fetch removed | drawn | `show-svg`, flow graphs |
| `image/png` | a PNG file, in base64 | as a picture | as it is | `show-image`, bytes, .NET pictures |
| `image/jpeg`, `image/gif`, `image/webp` | the file, in base64 | as a picture | made into a PNG by `sips` or `magick` | `show-image`, bytes |
| `application/json` | JSON text | as a tree that opens | plain text | `show-json` |
| `application/x-lispish-table` | `{"columns": [...], "rows": [[...]]}` | as a table | plain text, in aligned columns | `show-table` |

Where a host cannot draw a type, or drawing it fails, it shows `text/plain`. A type that nothing knows is not an error:
it is carried in the bundle for a host that does.

## Which form is drawn

A host that is given a bundle with several forms takes one. The forms come after the plain text in the order of their
names, with the images last, and the first that the host can draw is used. A page that can draw the Mermaid of a flow
draws it and not the SVG, because it can restyle it; a terminal cannot draw Mermaid without a tool, so it takes the
picture.

```lisp
(define both
  (displayed-bundle (show-mermaid "graph TD; A-->B")))
(sort (keys both))
;=> ("text/plain" "text/vnd.mermaid")
```

## Adding a type

A host decides what it draws. [In the browser](displayables-browser.md#adding-a-renderer) says how a page adds a renderer,
and a program makes a value of any type with `display`, whose data is its plain text too:

```lisp
(display "text/x-csv" "a,b")
;=> a,b
;as text/x-csv> a,b
```
