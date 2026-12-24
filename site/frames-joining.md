# Joining and reshaping

These verbs in [`lispish.frames`](data-frames.md) combine frames, or move values between rows and columns. Each returns
a new frame.

```lisp
(require lispish.frames :as f)
(define orders (f/columns :who #("ann" "bob" "cat") :qty #(5 6 7)))
(define people (f/columns :who #("bob" "ann") :city #("Oslo" "Rome")))

(f/join orders people :on :who :how :left)
```

## Joining

`f/join` matches the rows of two frames whose keys are equal. `:on` is a column name, or a vector of names. Use a map
such as `{:customer :id}` when the two frames use different names.

| `:how` | Rows returned |
|---|---|
| `:inner` (the default) | each pair that matches |
| `:left` | the pairs, and the left rows with no match |
| `:right` | the pairs, and the right rows with no match |
| `:full` | the pairs, and the rows of either side with no match |
| `:semi` | the left rows that have a match, once each |
| `:anti` | the left rows that have no match |

The result has the left frame's columns, then the right's other than its keys. A right column with a name that's taken
gets the ending `-right`, or the one you give as `:suffix`. A row with several matches appears once for each.

```lisp
(require lispish.frames :as f)
(define orders (f/columns :who #("ann" "bob" nil) :qty #(5 6 7)))
(define people (f/columns :name #("ann" "dee" nil) :qty #(1 2 3)))

(f/column-names (f/join orders people :on {:who :name}))
;=> #(:who :qty :qty-right)
(f/column (f/join orders people :on {:who :name} :how :anti) :qty)
;=> #(6 7)
```

A `nil` key never matches, not even another `nil`. Neither does `NaN`. Numbers match by value across int, double and
decimal columns: 2, `2.0` and `2.00M` are one key.

## Putting frames end to end

`f/append` puts the rows of each frame after those of the one before. It matches columns by name. A frame without a
column gets `nil` in its rows.

```lisp
(require lispish.frames :as f)

(f/append (f/columns :fruit #("apple") :count #(3))
          (f/columns :fruit #("fig") :price #(0.20M)))
```

A column of ints becomes double or decimal to take the other frame's numbers. Other types that differ make a column of
type `:any`, which keeps each value as it was.

## Columns into rows

`f/pivot-longer` turns the columns you name into rows. `:names-to` names the column that holds their old names, and
`:values-to` the one that holds their values. They're `:name` and `:value` unless you say.

```lisp
(require lispish.frames :as f)
(define wide (f/columns :fruit #("fig" "plum") :q1 #(1 4) :q2 #(2 3)))

(f/pivot-longer wide #(:q1 :q2) :names-to :quarter :values-to :sold)
```

## Rows into columns

`f/pivot-wider` does the opposite. Each different value of `:names-from` becomes a column that holds the values of
`:values-from`. The other columns say which row a value goes in.

```lisp
(require lispish.frames :as f)
(define sales (f/columns :fruit #("fig" "fig" "plum") :quarter #("q1" "q2" "q2") :sold #(1 2 3)))

(f/pivot-wider sales :names-from :quarter :values-from :sold)
```

A cell with no value is `nil`. Two values for one cell are an error unless `:combine` says what to do. It takes `:sum`,
`:mean`, `:min`, `:max`, `:median`, `:count`, `:first`, `:last`, or a function of a vector of the values.

```lisp
(require lispish.frames :as f)
(define sales (f/columns :fruit #("fig" "fig") :quarter #("q1" "q1") :sold #(1 2)))

(f/column (f/pivot-wider sales :names-from :quarter :values-from :sold :combine :sum) :q1)
;=> #(3)
```
