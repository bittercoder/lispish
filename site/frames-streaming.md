# Large files

`f/sink` runs a [lazy plan](frames-lazy.md) and writes its rows to a file a *batch* at a time. A batch is a group of
rows, 20,000 unless you set `:batch`. Use it for a file that's too big to read into memory.

```lisp
(require lispish.frames :as f)
(f/write (f/columns :product ["apple" "pear" "fig"] :units [3 0 5]) "sales.csv")

(-> (f/scan "sales.csv")
    (f/where (> :units 0))
    (f/with :pairs (quot :units 2))
    (f/sink "sold.csv"))
;=> 2
```

`f/sink` returns the number of rows it wrote. It writes CSV and TSV, and takes `:separator`. For a name that doesn't
end `.csv`, `.tsv` or `.tab`, say `:format :csv` or `:tsv`. The file is replaced only after every row is
written, so a sink that fails leaves what was there. That also means a plan can write over the file it reads.

## What stays in memory

Most steps work on one batch and then drop it. `f/explain` marks the steps that keep more than that.

```lisp
(require lispish.frames :as f)
(f/write (f/columns :region ["north" "south"] :units [3 5]) "sales.csv")

(-> (f/scan "sales.csv")
    (f/where (> :units 0))
    (f/group-by :region)
    (f/agg :total (sum :units) :middle (median :units))
    (f/sort-by :total)
    (f/explain))
;out> scan "sales.csv"
;out> where (> :units 0)
;out> group-by :region
;out> agg :total (sum :units) :middle (median :units)  ; holds a row for each group and every value for median
;out> sort-by :total  ; holds every row
```

| Step | What it keeps |
| --- | --- |
| `f/where`, `f/with`, `f/select`, `f/drop`, `f/rename`, `f/head` | one batch |
| `f/drop-missing`, `f/fill-missing`, `f/pivot-longer` | one batch |
| `f/join` with `:inner`, `:left`, `:semi` or `:anti` | the whole right side |
| `f/group-by` then `f/agg` | a row for each group |
| `median` and `n-distinct` in that `f/agg` | also every value, or each different value |
| `f/tail` | the last rows |

Other steps hold every row that reaches them. These include `f/sort-by`, `f/distinct`, `f/append`, `f/describe`,
`f/pivot-wider` and a `:right` or `:full` join. So does a summary in `f/where` or `f/with`, and your own function of a
column in `f/agg`. JSON, Markdown and HTML files are always read whole.

## Column types

`f/sink` reads a CSV file once to [find its column types](frames-files.md#types-when-reading), then again for the rows.
Every batch has the same types. It reads the file only once if you give `:infer false`, or `:types` for every column you
use and none of them is `:date`.

A column that `f/with` computes gets its type from its values. A batch could make an `int` column where the whole column
is `double`. `f/sink` still writes what `f/collect` would:

```lisp
(require lispish.frames :as f)
(f/write (f/columns :units [3 0 5]) "sales.csv")

(-> (f/scan "sales.csv")
    (f/with :price (if (> :units 4) 0.5 1))
    (f/with :cost (* :units :price))
    (f/sink "costs.csv" :batch 1))
(f/to-csv (f/read "costs.csv"))
;=> "units,price,cost\n3,1.0,3.0\n0,1.0,0.0\n5,0.5,2.5\n"
```

Here a later step reads `:price`, so the step that makes it holds every row. Writing `1.0` instead of `1` lets it work a
batch at a time.

A step holds every row when the type of a column isn't known before its rows are read, and that matters:

- A later step reads the column. An `if` with branches of different types does this. So does a call to your own function
  or to a .NET method.
- A value of that kind goes into `str`, arithmetic or another function within one expression.
- The branches of an `if` are a number and a string.
- `f/pivot-longer` puts columns of different types into one, and a later step reads it.

A `median` or other summary of such a column holds the values it summarises. `f/explain` doesn't mark these steps,
because it doesn't read the rows. Arithmetic on numeric columns, comparisons, `str` of columns, `double`, `int` and
`decimal` have known types. [`f/batch`](frames-channels.md#batches) holds every row in the same cases.

## Errors and limits

One column can't be written a batch at a time: one that nothing reads, made by your own function, with a double in some
rows and text in others.

```lisp
(require lispish.frames :as f)
(f/write (f/columns :units [3 5]) "sales.csv")
(defn label [units] (if (> units 4) "many" 0.5))

(f/sink (f/with (f/scan "sales.csv") :label (label :units)) "labels.csv" :batch 1)
;error> f/sink: :label is double in some rows and string in others, so it cannot be read a batch at a time
```

Return one type from the function, such as with `str`. `f/group-by` gives the same error for a key that mixes `int` and
`double` where two whole numbers above 2 to the power 53 become one double.

An error from a step names the line of the file. If a step up to that point calls your own function, the error names
the lines of the batch instead. Finding the one line would call your function again. `f/head` stops reading once it has its rows, so it doesn't
check the lines after them. It reads on if an earlier step computes a column whose type isn't known in advance.

A record of a CSV or TSV file can have 1,000,000 characters. This stops a quote that's never closed from reading the
rest of the file into memory. Pass `:max-record` to `f/scan` or `f/read` for longer records.

## Batches in your own code

[`f/batch`](frames-channels.md#batches) also takes a plan. It returns a channel of frames and runs the plan as you take
them.

```lisp
(require lispish.frames :as f)
(f/write (f/columns :units [3 0 5 2]) "sales.csv")

(def batches (f/batch 2 (f/where (f/scan "sales.csv") (> :units 0))))
(map f/shape (expect (Vector Frame) (await (ch/into [] batches))))
;=> ([2 1] [1 1])
```

`f/collect` also reads in batches when a plan filters a CSV or TSV file before doing anything else to it. It keeps only
the rows that pass.
