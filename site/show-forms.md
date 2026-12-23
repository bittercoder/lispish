# Show forms

A *show form* makes a [displayable value](displayables.md) from data of one format, such as HTML or JSON.

```lisp
(show-html "<p>Hello, <b>world</b></p>")
;=> <p>Hello, <b>world</b></p>
;as text/html> <p>Hello, <b>world</b></p>
```

For a media type with no show form, use [`display`](displayables.md#bundles).

## Markup and drawings

For these three, the source you pass in is also the plain text.

### HTML

`show-html` shows markup. A page [removes scripts and outside addresses](displayables-browser.md#what-is-removed-from-html)
before drawing it.

### SVG

`show-svg` shows an SVG document as a picture.

```lisp
(show-svg "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 40 20'><rect width='40' height='20' fill='#36c'/></svg>")
;as image/svg+xml> <svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 40 20'><rect width='40' height='20' fill='#36c'/></svg>
```

### Mermaid

`show-mermaid` shows a [Mermaid](https://mermaid.js.org) diagram.

```lisp
(show-mermaid "graph LR; A-->B")
;mermaid> graph LR; A-->B
```

## Pictures

`show-image` shows a picture from bytes, or from base64 text. Its plain text gives the type and size. [Images](images.md)
covers the types it recognises.

```lisp
(show-image "iVBORw0KGgoAAAANSUhEUgAAAEAAAABAAQMAAACQp+OdAAAABlBMVEV8bPBc0LgiB9HrAAAAGklEQVR42mNgYPj/H4IHB2NwuYaBYTR88DIA8wL/AcYaMQYAAAAASUVORK5CYII=")
;=> [image/png, 101 bytes]
```

## Data

### JSON

`show-json` shows data as JSON, which a page draws as a tree you can open and close.

```lisp
(show-json {"name" "Ada" "langs" #("lisp" "ml")})
;as application/json> {"langs":["lisp","ml"],"name":"Ada"}
```

It takes maps, vectors, lists, strings, numbers, booleans and `nil`:

- Keys are written in order of their names, and a keyword loses its colon.
- `NaN` and the infinities become `null`.
- Any other value, such as a set or a record, becomes a string.

A string passed as the whole argument is taken to be JSON already, and isn't checked.

### Tables

`show-table` takes the column names and the rows, each a vector or list. A page draws a table. The plain text lines up
the columns.

```lisp
(define table (show-table #("name" "n") #(#("ann" 1) #("bob" 22))))
(println (get (displayed-bundle table) "text/plain"))
;out> name  n
;out> ann   1
;out> bob   22
```

A short row is padded with empty cells in the plain text. Cells past the last column are left out of the plain text, but
a page still draws them.
