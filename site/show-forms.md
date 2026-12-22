# Show forms

A show form makes a value that is only for showing, from the data of one media type. Each gives the data as its plain
text where that makes sense, and says what it is where it does not. The forms are made with `display`, which takes any
media type; [media types](media-types.md) lists what is drawn.

## show-html

`show-html` shows markup. A page draws it with what could run or fetch removed ([in the
browser](displayables-browser.md#what-is-removed-from-html)); anywhere else the markup is the plain text.

```lisp
(show-html "<p>Hello, <b>world</b></p>")
;=> <p>Hello, <b>world</b></p>
;as text/html> <p>Hello, <b>world</b></p>
```

## show-svg

`show-svg` shows an SVG document, as a picture on a page and in a terminal that draws images.

```lisp
(show-svg "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 40 20'><rect width='40' height='20' fill='#36c'/></svg>")
;as image/svg+xml> <svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 40 20'><rect width='40' height='20' fill='#36c'/></svg>
```

## show-mermaid

`show-mermaid` shows a [Mermaid](https://mermaid.js.org) diagram.

```lisp
(show-mermaid "graph LR; A-->B")
;mermaid> graph LR; A-->B
```

## show-image

`show-image` shows a picture of bytes, or of text that is bytes in base64. It finds the type from the first bytes, or
takes it first where they do not say. The plain text says what it is. [Images](images.md) has more.

```lisp
(show-image "image/png" "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==")
;=> [image/png, 70 bytes]
```

## show-json

`show-json` shows data as JSON. A page draws a tree whose branches open. It takes text that is JSON already, or a map,
vector, list, string, number, boolean or `nil`, which it writes as JSON (a number is written the same in every culture, `NaN` and the infinities as `null`, anything else as a string, the names of keywords are used for keys, and keys are written in the order of their names).

```lisp
(show-json {"name" "Ada" "langs" #("lisp" "ml")})
;as application/json> {"langs":["lisp","ml"],"name":"Ada"}
```

## show-table

`show-table` takes the names of the columns and the rows, each a vector or list of cells. A page draws a table, whose
cells are text; the plain text has its columns lined up. A row with fewer cells than there are columns is padded with empty ones.

```lisp
(define table (show-table #("name" "n") #(#("ann" 1) #("bob" 22))))
(println (get (displayed-bundle table) "text/plain"))
;out> name  n
;out> ann   1
;out> bob   22
```
