# Lazy plans

A *lazy plan* is a list of steps on a [frame](data-frames.md) that haven't run yet. Lispish can see the whole list before
it reads anything, so it reads only what the steps use. `f/scan` starts a plan from a file, and `f/collect` runs it.

```lisp
(require lispish.frames :as f)
(f/write (f/columns :product #("apple" "pear" "fig") :units #(3 0 5) :price #(0.50 0.75 1.50))
         "sales.csv")

(-> (f/scan "sales.csv")
    (f/where (> :units 0))
    (f/select :product :units)
    (f/collect))
```

## Writing a plan

The verbs that work on a frame work on a plan, and each returns a new plan. These are the verbs for
[selecting and changing](frames-selecting.md), [grouping](frames-grouping.md) and
[joining and reshaping](frames-joining.md). Both sides of `f/join` and `f/append` can be plans or frames.

`f/scan` reads the same files as [`f/read`](frames-files.md#files), with the same options. `f/lazy` starts a plan from a
frame you already have.

A plan isn't a frame. Functions such as `f/column`, `f/write` and `count` need you to run it with `f/collect` first.
Each `f/collect` reads the file again.

```lisp
(require lispish.frames :as f)
(define plan (f/lazy (f/columns :units #(3 0 5))))

(f/column plan :units)
;error> f/column: expected a frame, but was given a lazy plan
```

## Seeing what will run

`f/explain` prints a plan's steps in the order they'll run, then returns the plan. You can put it in the middle of a
`->` chain.

```lisp
(require lispish.frames :as f)
(f/write (f/columns :product #("pear" "apple") :units #(0 3) :price #(0.75 0.50)) "sales.csv")

(define plan
  (-> (f/scan "sales.csv" :types {:units :int})
      (f/sort-by :product)
      (f/where (> :units 0))
      (f/select :product :units)
      (f/explain)))
;out> scan "sales.csv", reading 2 of 3 columns: :product :units
;out> where (> :units 0)  ; moved before sort-by
;out> sort-by :product  ; holds every row
;out> select :product :units
```

A note after `;` also says when [`f/sink`](frames-streaming.md#what-stays-in-memory) has to keep rows.

Here `:price` is never read into the frame, and rows are dropped before the sort. Only CSV and TSV files can leave
columns out. Other formats are read whole.

A filter moves earlier only when that can't change the result or hide an error. It can always move past `f/select`,
`f/drop` and `f/rename`, unless it's a function of a whole row. A filter with a summary stays after `f/rename`.

Moving past `f/sort-by`, `f/with` or `f/join` needs a filter that can't fail, so Lispish has to know the column types. It
doesn't know the types of a CSV file until it reads it. Give `:types` to filter earlier.

## Errors

A step is checked when you write it, as far as the column names allow. A CSV or TSV scan reads the first line of the file
for them.

```lisp
(require lispish.frames :as f)
(f/write (f/columns :units #(3 0 5)) "sales.csv")

(f/where (f/scan "sales.csv") (> :unit 0))
;error> f/where: there is no column :unit; the columns are :units. To mean the keyword itself, write (lit :unit)
```

Errors that depend on the values are thrown by `f/collect`. They still point at the step that caused them. Some steps
can only be checked this way: those after a JSON, Markdown or HTML scan, or after `f/pivot-wider`.

## When your code runs

A variable in an expression is read when you write the step. Changing it later doesn't change the plan.

```lisp
(require lispish.frames :as f)
(define least 4)
(define plan (f/where (f/lazy (f/columns :units #(3 8 5))) (> :units least)))

(define least 100)
(f/column (f/collect plan) :units)
;=> #(8 5)
```

A function that's called for each row runs when the plan is collected. It runs for the same rows as it would without a
plan.
