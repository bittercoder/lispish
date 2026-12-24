# Showing a frame

A [frame](data-frames.md) is [displayable](displayables.md). Return one and a page draws it as a table.

```lisp
(require lispish.frames :as f)

(f/columns :n (range 1 101)
           :square (map (=> n (* n n)) (range 1 101)))
```

The table shows the first 50 rows, and a line under it says how many there are. Click a heading to sort by that column,
again to reverse it, and a third time to restore the order. Sorting only reorders the rows shown.

## Choosing how many rows

`show-frame` takes `:limit`, the number of rows to show. `nil` shows all of them.

```lisp
(require lispish.frames :as f)

(show-frame (f/columns :n (range 0 100)) :limit 5)
```

A page holds only the rows shown, so a large frame stays small. With `:limit nil`, every row is written to the page.

## Plain text

The terminal REPL shows a frame as ruled text, and so does `display!` in a script. Numbers line up on the right and a missing value is
`nil`.

```lisp
(require lispish.frames :as f)
(define stock (f/columns :fruit #("apple" "pear") :count #(3 nil)))

(println (get (displayed-bundle (show-frame stock)) "text/plain"))
;out> ┌────────┬───────┐
;out> │ fruit  │ count │
;out> │ string │   int │
;out> ├────────┼───────┤
;out> │ apple  │     3 │
;out> │ pear   │   nil │
;out> └────────┴───────┘
;out> 2 rows, 2 columns
```

A cell wider than 40 columns is cut short with `…`, and a line break in one is written `\n`. A page shows the whole
value.

`println` of a frame itself prints a summary:

```lisp
(require lispish.frames :as f)
(println (f/columns :fruit #("apple" "pear")))
;out> #<frame 2 rows :fruit>
```

## While a program runs

`display!` shows a frame straight away. To replace a table as new data arrives, give it an id with
[`update-display`](displayable-protocol.md#showing-a-value-while-a-program-runs).
[Frames from rows as they arrive](frames-channels.md#a-table-that-keeps-up) keeps a table of totals up to date.

```lisp
(require lispish.frames :as f)

(doseq (n (range 1 4))
  (display! (update-display "count" (f/columns :n (range 0 n)))))
```
