# Grouping and summarising

`f/group-by` puts the rows of a [frame](data-frames.md) into groups. `f/agg` returns a frame with one row for each
group.

```lisp
(require lispish.frames :as f)
(def sales (f/columns :region ["north" "south" "north" "south"]
                      :fruit ["apple" "apple" "pear" "apple"]
                      :units [3 1 nil 8]))

(-> sales
    (f/group-by :region)
    (f/agg :orders (count)
           :sold (sum :units)))
```

The result has a column for each key, then one for each name and summary. Groups stay in the order they first appear.
Use [`f/sort-by`](frames-selecting.md#sorting) for another order.

## Keys

A key is a column, or a name and an [expression](frames-expressions.md) in parentheses. Give more than one key to group
by each combination of them. Rows with a `nil` key make a group of their own.

```lisp
(require lispish.frames :as f)
(def stock (f/columns :fruit ["apple" "fig" "plum" "pear"] :count [3 40 2 25]))

(def sizes (f/group-by stock (:plenty (> :count 10))))
(f/column (f/agg sizes :fruit (join " " :fruit)) :fruit)
;=> ["apple plum" "fig pear"]
```

A grouped frame is a value like the frame it came from. It never changes, and you can summarise it more than once.
Returning one draws its rows, with the number of groups under them. `f/grouped?` returns `true` for one.

```lisp
(require lispish.frames :as f)
(f/grouped? (f/group-by (f/columns :units [3 1]) :units))
;=> true
```

## Summaries

| Summary | Returns |
|---|---|
| `(count)` | the number of rows |
| `(count :x)` | the number of values that aren't `nil` |
| `(sum :x)`, `(mean :x)`, `(median :x)` | for numbers |
| `(min :x)`, `(max :x)` | for numbers, text and dates |
| `(n-distinct :x)` | the number of different values |
| `(first :x)`, `(last :x)` | the first or last value |

Summaries skip `nil`. A group with no values has a `count`, `sum` and `n-distinct` of 0, and `nil` for the others. A
`NaN` makes `sum`, `mean`, `median`, `min` and `max` return `NaN`.

What you summarise can be an expression, and you can calculate with the results.

```lisp
(require lispish.frames :as f)
(def orders (f/columns :units [3 1 8] :price [2.0M 4.0M 1.0M]))

(f/agg orders :revenue (sum (* :units :price))
              :spread (- (max :units) (min :units))
              :average (/ (sum :units) (count)))
```

Without `f/group-by`, `f/agg` summarises the whole frame in one row. A column outside a summary is an error, because it
has a value for every row.

```lisp
(require lispish.frames :as f)
(f/agg (f/columns :units [3 1]) :x (+ :units 1))
;error> f/agg: :units has a value in every row, but a summary needs one value for each group. Summarise it, as (sum :units)
```

## Your own summaries

A function that's given a column in `f/agg` gets a vector of the group's values. It's called once for each group.

```lisp
(language :types :loose)   ; xs is a column, which may hold nil
(require lispish.frames :as f)
(defn range-of [xs]
  (let [present (filter (fn [x] (not (nil? x))) xs)]
    (- (apply max present) (apply min present))))
(def t (f/columns :team ["a" "a" "b" "b"] :score [3 nil 5 9]))

(f/column (f/agg (f/group-by t :team) :range (range-of :score)) :range)
;=> [0 4]
```

The vector includes the `nil`s. That keeps two columns in step when a function takes both. Arithmetic, comparisons and
functions such as `inc`, `abs` and `double` don't take vectors: use them on a summary or inside one.

## Summaries in other verbs

In `f/with`, `f/where` and `f/sort-by`, a summary is of the whole frame and has the same value in every row.

```lisp
(require lispish.frames :as f)
(def sales (f/columns :fruit ["apple" "pear" "fig"] :units [6 3 1]))

(f/column (f/with sales :share (/ :units (sum :units))) :share)
;=> [0.6 0.3 0.1]
(f/column (f/where sales (> :units (mean :units))) :fruit)
;=> ["apple"]
```

In those verbs, `first`, `last` and `(count :x)` aren't summaries. Like your own functions, they're given the value in each
row.

## Describing a frame

`f/describe` returns a row for each column of a frame: its type, how many values it has and is missing, and what they
range over.

```lisp
(require lispish.frames :as f)

(f/describe (f/columns :fruit ["apple" "fig" nil] :count [3 40 12]))
```
