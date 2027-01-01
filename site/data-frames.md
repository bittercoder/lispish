# Data frames

A *frame* is a table with named columns, where every column has a type. Use one for data that has the same fields in
every row, such as orders or test results. Frames are in `lispish.frames`, a
[built-in module](loading.md#built-in-modules).

```lisp
(require lispish.frames :as f)

(f/columns :name ["Ada" "Grace" "Alan"]
           :born [1815 1906 1912])
```

The page draws the frame that the example returns. A frame never changes, so you can
[send it to a process](process-sharing.md). For a worked example that ends in a live chart, follow the
[tutorial](frames-tutorial.md).

Read these first, in order:

1. [Making a frame](frames-creating.md) from values, records or objects.
2. [Selecting and changing](frames-selecting.md): filter rows, add columns and sort.
3. [Grouping](frames-grouping.md) to total and summarise.

Then read what your task needs:

- To read or write CSV, JSON, Markdown or HTML, see [Reading and writing](frames-files.md).
- To combine two frames, see [Joining and reshaping](frames-joining.md).
- To change how a table is drawn, see [Showing a frame](frames-showing.md). To plot one, see [Charts](frames-charts.md).
- To collect rows as a program produces them, see [Rows as they arrive](frames-channels.md).
- To read only the parts of a file that you use, see [Lazy plans](frames-lazy.md). For a file too big for memory, see
  [Large files](frames-streaming.md).
- To query with SQL, or use Parquet and Arrow, see [SQL, Parquet and Arrow](frames-duckdb.md).

If something is slow, [How a frame is stored](frames-storage.md) and [benchmarks](frames-benchmarks.md) explain why.

## Rows

A frame is also a [sequence](sequences.md) of its rows. Each row is a map keyed by the column names as keywords, so
`map`, `filter`, `reduce` and `count` work on it.

```lisp
(require lispish.frames :as f)
(def people (f/columns :name ["Ada" "Grace"] :born [1815 1906]))

(count people)
;=> 2
(map (fn [row] (get row :name)) people)
;=> ("Ada" "Grace")
(count (filter (fn [row] (> (get row :born) 1900)) people))
;=> 1
```

These return ordinary sequences and numbers. To keep rows and get a frame back, use
[`f/where`](frames-selecting.md#choosing-rows).

## Taking a frame apart

`f/column` returns a column as a vector. `f/row` returns one row as a map, and `f/cell` returns one value. Rows count
from 0, and a row that isn't there is `nil`.

```lisp
(require lispish.frames :as f)
(def people (f/columns :name ["Ada" "Grace"] :born [1815 1906]))

(f/column people :born)
;=> [1815 1906]
(get (f/row people 1) :name)
;=> "Grace"
(f/cell people 0 "born")
;=> 1815
(f/cell people 5 :born)
;=> nil
```

You can name a column with a keyword or a string: `:born` and `"born"` are the same column. A name that isn't there is
an error.

```lisp
(require lispish.frames :as f)
(f/column (f/columns :born [1815]) :age)
;error> f/column: there is no column :age; the columns are :born
```

## Names, size and types

`f/column-names` returns the names in order. `f/shape` returns the number of rows and the number of columns.

```lisp
(require lispish.frames :as f)
(def people (f/columns :name ["Ada" "Grace"] :born [1815 1906]))

(f/column-names people)
;=> [:name :born]
(f/shape people)
;=> [2 2]
```

`f/schema` returns a frame with a row for each column, holding its name under `:column` and its type under `:type`.
[Column types](frames-creating.md#column-types) lists the types.

```lisp
(require lispish.frames :as f)

(f/schema (f/columns :name ["Ada"] :born [1815]))
```
