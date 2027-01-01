# Data and display

This section is for working with tables of data and for showing results as charts, pictures and diagrams. A *frame* is a
table with named columns, such as one row for each order:

```lisp
(require lispish.frames :as f)

(def orders (f/columns :item ["tea" "cake"] :qty [2 1]))

(f/column orders :qty)
;=> [2 1]
```

`f/columns` takes each column's name, followed by its values. `f/column` returns the values of one column.

Read [data frames](data-frames.md) first, or follow the [tutorial](frames-tutorial.md), which goes from a few orders to
a live chart. You don't need the rest until your task calls for it.

## Data frames

- **Get data in.** [Make a frame](frames-creating.md) from values you have, or
  [read and write files](frames-files.md) such as CSV and JSON.
- **Answer questions.** [Select and change](frames-selecting.md) rows and columns with
  [column expressions](frames-expressions.md). [Group](frames-grouping.md) rows to get totals, and
  [join](frames-joining.md) two frames that share a key.
- **Show the result.** [Show a frame](frames-showing.md) as a table, or [draw a chart](frames-charts.md).
- **Catch mistakes early.** [Column types](frames-types.md) let your editor report a wrong column name.
- **Handle bigger or live data.** [Lazy plans](frames-lazy.md) read only what they use, and
  [large files](frames-streaming.md) don't have to fit in memory. [Rows that arrive over time](frames-channels.md) can
  be collected into a frame. For SQL, Parquet and Arrow, there's [DuckDB](frames-duckdb.md).

## Inside data frames

Read these when you want to know why something is slow, or how frames work. Start with
[how a frame is stored](frames-storage.md). Then see [how expressions are computed](frames-kernels.md),
[how lazy plans run](frames-execution.md), [how `lispish.duck` works](frames-duckdb-internals.md) and the
[benchmarks](frames-benchmarks.md).

## Displayables

A *displayable* value can be shown as a picture, a diagram or a table, as well as text. Start with
[showing more than text](displayables.md). The [show forms](show-forms.md) make one from data such as HTML or JSON, and
[images](images.md) covers pictures.

To show your own types this way, follow the [tutorial](displayables-tutorial.md) or read
[the Displayable protocol](displayable-protocol.md). What you see depends on where the code runs:
[in the browser](displayables-browser.md) or [in a terminal](displayables-terminal.md). [Media types](media-types.md)
lists the formats that are drawn.
