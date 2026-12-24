# How lazy plans run

A [lazy plan](frames-lazy.md) is a list of steps that haven't run. Before running them, Lispish rearranges the list so
that it reads and keeps less. It never changes what the plan returns, or whether it throws.

```lisp
(require lispish.frames :as f)
(f/write (f/columns :product #("apple" "pear") :units #(0 3) :price #(0.50 0.75)) "sales.csv")

(define plan
  (-> (f/scan "sales.csv" :types {:units :int})
      (f/sort-by :product)
      (f/where (> :units 0))
      (f/select :product)
      (f/explain)))
;out> scan "sales.csv", reading 2 of 3 columns: :product :units
;out> where (> :units 0)  ; moved before sort-by
;out> sort-by :product  ; holds every row
;out> select :product
```

## What gets rearranged

**Unused columns aren't read.** Lispish works backwards from the result to find the columns each step needs. This works
for CSV, TSV and Parquet files. A CSV file's other fields are still scanned, but no strings are made for them. An Arrow
file's batches are converted whole, and the other columns are then dropped.

**Filters run earlier.** A filter moves past `f/select`, `f/drop` and `f/rename`, unless it's a function of a whole row.
Moving it past `f/sort-by`, `f/with` or a join changes which rows each one sees. It moves only when neither can throw,
and Lispish needs the column types to know that.

**Filtered rows are dropped during the read.** When a CSV or TSV plan starts by picking rows and columns, `f/collect`
reads it in batches and keeps only the rows that pass.

## Batches

`f/sink` reads 20,000 rows at a time unless you set `:batch`. A step can then work in one of these ways.

| A step | Keeps between batches |
|---|---|
| works on each batch by itself | nothing |
| feeds `f/agg` summaries | a total for each group |
| joins with `:inner`, `:left`, `:semi` or `:anti` | the whole right side |
| needs every row, such as `f/sort-by` | every row that reaches it |

[What stays in memory](frames-streaming.md#what-stays-in-memory) lists which verb does which. A `median` keeps every
value, and `n-distinct` keeps every different one, so grouping doesn't bound their memory.

## Why some steps hold every row

A column made by `f/with` gets its type from its values. Take `(if (> :units 4) 0.5 1)`. One batch could make an int
column and the next a double column, although the whole column would be double.

Before it runs a step in batches, Lispish predicts the types an expression can make from the types of the input
columns. If two batches could differ in a way that changes a later result, the step runs on all the rows at once.
Ints among doubles are fine when nothing reads them: they're written as doubles.

This costs memory, not correctness. `f/explain` can't mark these steps, because it doesn't read any rows. Make both
branches the same type to avoid it, as `(if (> :units 4) 0.5 1.0)`.

## Errors

A failing step in `f/sink` should name a line of the file, but a kernel only knows that something in a batch failed. So
Lispish runs that batch's steps again, one row at a time, until a row fails.

It doesn't do that if a step calls your function, because your function might print or count. The error then names the
lines of the batch.
