# Data and display

A *frame* is a table with named columns. A *displayable* value can be shown as a picture, a diagram or a table as well
as text.

```lisp
(require lispish.frames :as f)

(define orders (f/columns :item #("tea" "cake") :qty #(2 1)))

(f/column orders :qty)
;=> #(2 1)
```

## Data frames

[Data frames](data-frames.md) introduces them, and the [tutorial](frames-tutorial.md) goes from a few orders to a live
chart. You can [group](frames-grouping.md), [join](frames-joining.md) and [chart](frames-charts.md) a frame.

## Large and external data

[Lazy plans](frames-lazy.md) read only what they use, and [streaming](frames-streaming.md) handles files too big to load.
[SQL, Parquet and Arrow](frames-duckdb.md) use DuckDB.

## Inside data frames

[How a frame is stored](frames-storage.md) starts a set of pages on how frames work, with
[benchmarks](frames-benchmarks.md).

## Displayables

[Showing more than text](displayables.md) covers diagrams, images and HTML. You can make
[your own types displayable](displayable-protocol.md).
