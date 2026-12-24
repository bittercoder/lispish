# Media types

A *media type* names the format of one form in a [bundle](displayables.md#bundles). This table lists the types that are
drawn.

| Media type | Data | In a browser | In a [kitty terminal](displayables-terminal.md) | Made by |
|---|---|---|---|---|
| `text/plain` | any text | text | text | every bundle |
| `text/html` | HTML | [sanitised](displayables-browser.md#what-is-removed-from-html) | plain text | `show-html` |
| `text/vnd.mermaid` | Mermaid source | diagram | diagram, with `mmdc` | `show-mermaid`, [flow graphs](flow-render.md) |
| `image/svg+xml` | SVG document | picture, sanitised | picture | `show-svg`, flow graphs |
| `image/png` | base64 | picture | picture | `show-image`, bytes, .NET pictures |
| `image/jpeg`, `image/gif`, `image/webp` | base64 | picture | picture, with `sips` or `magick` | `show-image`, bytes |
| `application/json` | JSON text | tree | plain text | `show-json` |
| `application/x-lispish-table` | [JSON of a table](#tables) | table | plain text | [frames](frames-showing.md), `show-frame` |

Where a host can't draw a form, it shows `text/plain`.

## Which form is drawn

The forms after `text/plain` are ordered by media type name, with images last.

- A browser page takes the first one. If it can't draw that one, it shows the plain text.
- A terminal tries the images first, then the others, until one draws.

A flow graph has both Mermaid and SVG. A page draws the Mermaid, which follows the page's theme. A terminal draws the
SVG, which doesn't need `mmdc`.

## Tables

The data of `application/x-lispish-table` is a JSON object:

```json
{"columns": ["name", "born"], "types": ["string", "int"], "rows": [["Ada", 1815]], "total": 1}
```

`total` is the number of rows in the whole table, which can be more than `rows` holds. You can leave `types` and `total`
out. A cell is `null` where it's missing. Some numbers are written as strings, so that JavaScript shows them exactly.

## Other types

A bundle can hold any media type. A host that doesn't know it ignores it.

```lisp
(display "text/x-csv" "a,b")
;=> a,b
;as text/x-csv> a,b
```

You can [add a renderer](displayables-browser.md#adding-a-renderer) to draw a new type in a browser page.
