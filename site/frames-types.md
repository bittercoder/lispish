# Column types

A frame type can say which columns a [data frame](data-frames.md) has and what each holds. The editor and `lispish check`
use it to find a wrong column name before your program runs.

```lisp
(require lispish.frames :as f)
(def sales (f/columns :fruit ["apple" "pear"] :units [12 nil]))

(expect (Frame {:fruit String :units (or Int64 nil)}) sales)

(expect (Frame (open {:units Int64})) sales)
;error> expect: column :units of the value must have no missing values, but row 2 has none
```

## Writing the type

| Type | Means |
| --- | --- |
| `(Frame {:fruit String :units Int64})` | these columns and no others |
| `(Frame (open {:units Int64}))` | at least this column |
| `(Frame Sale)` | a column for each field of the record or [shape](shapes.md) `Sale` |
| `(Plan {:units Int64})` | a [lazy plan](frames-lazy.md) that gives these columns |
| `Frame` | any columns |

A column that may have missing values is `(or T nil)`. Write a name that isn't a keyword as a string, as in
`{"Unit Price" Decimal}`.

The columns of a frame are checked when the value arrives. The columns of a plan aren't checked at run time.

## Where the columns are known from

You don't have to write a type for the editor to know the columns. It reads them from `f/columns`, `f/rows` and `f/from`
when the values are written out, and from records. The verbs carry them on, so `f/select`, `f/with`, `f/agg`, `f/join` and
the others each return a frame whose columns are known.

A file that's read with `f/read` or `f/scan` has unknown columns. Use `expect` to say what they are.

```lisp no-run
(def sales (expect (Frame Sale) (f/read "sales.csv")))
```

## What you get

After a verb, the editor and the REPL offer the columns with their types. It reports a column that isn't there, a text
column compared with a number, and an `f/where` test that isn't a `Boolean`.

Nothing is reported about columns that can't be known. A column name held in a variable makes the frame's columns open,
and so does `f/pivot-wider`, which names columns after the data.
