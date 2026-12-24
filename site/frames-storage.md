# How a frame is stored

A [frame](data-frames.md) is a list of columns, and each column holds its values in one .NET array. That's why a
calculation over a column can run as a tight loop, without creating a Lispish value for each cell.

```lisp
(require lispish.frames :as f)

(f/schema (f/columns :name #("Ada" nil) :born #(1815 1906) :tag #(1 "one")))
```

## Typed columns

A column's [type](frames-creating.md#column-types) picks its array.

| Column type | Array |
|---|---|
| `:int` | `long[]` |
| `:double` | `double[]` |
| `:decimal` | `decimal[]` |
| `:string` | `string[]` |
| `:bool` | `bool[]` |
| `:date` | `DateTime[]`, for days too |
| `:any` | an array of Lispish values |

An `:any` column is the slow case. It holds each value as the language does, so nothing can be read as plain numbers. It's
what you get from a mix of types, or from an integer too large for 64 bits.

## Missing values

A column with missing values has a second array, `bool[]`, that's `true` where a cell is missing. A column with none has
no second array. Loops that need the check can then skip it.

The value array has a slot for a missing cell too. Nothing reads it. An `:any` column has no mask, and holds `nil`
instead.

## Sharing and copying

A frame never changes, so two frames can hold the same array. Some verbs only build a new list of columns, and cost the
same for ten rows as for ten million.

| Shares the arrays | Copies the rows it returns |
|---|---|
| `f/select`, `f/drop`, `f/rename` | `f/where`, `f/drop-missing`, `f/distinct` |
| `f/head`, `f/tail` | `f/sort-by`, `f/join`, `f/append` |
| the columns that `f/with` doesn't change | `f/pivot-longer`, `f/pivot-wider` |

A verb that copies makes new arrays for every column of its result. Drop the columns you don't need before a large sort
or join. If `f/where` keeps every row, it returns the same frame.

`f/sort-by` sorts a list of row numbers by the key columns, then copies the rows in that order. `f/join` and
`f/group-by` give each distinct key a number, using a hash table for each key column. All of this runs on one thread.

```lisp
(require lispish.frames :as f)
(define sales (f/columns :fruit #("apple" "fig") :units #(3 8) :note #("ripe" "dry")))

(-> sales
    (f/select :fruit :units)   ; shares both arrays
    (f/sort-by (desc :units))) ; copies two columns, not three
```

## Where values are created

Lispish creates a value for a cell when your code asks for one: `f/column`, `f/row`, mapping over a frame, or calling
your own function in an expression. Keep that work inside [column expressions](frames-expressions.md) where you can.
[How expressions are computed](frames-kernels.md) says which ones avoid it.

Reading a CSV file creates a .NET string for every field it keeps. `f/read` holds them all while it works out each
column's type, then parses them into the typed arrays. A file takes much more memory to read than the frame it
becomes. [`f/scan`](frames-lazy.md) can leave columns out, and filter rows as it reads.
