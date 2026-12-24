# Selecting and changing

The verbs in [`lispish.frames`](data-frames.md) pick rows and columns, add new ones and put them in order. Each returns a
new frame, so you can chain them with [`->`](pipelines.md).

```lisp
(require lispish.frames :as f)
(define sales (f/columns :fruit #("apple" "pear" "fig" "plum")
                         :units #(12 3 0 8)
                         :price #(0.50M 0.75M 0.20M 0.40M)))

(-> sales
    (f/where (> :units 0))
    (f/with :total (* :units :price))
    (f/sort-by (desc :total))
    (f/select :fruit :total))
```

`(> :units 0)` is a *column expression*, where a keyword means that column's value. [Column
expressions](frames-expressions.md) explains what you can write in one.

## Choosing rows

`f/where` keeps the rows where an expression is true. `f/head` and `f/tail` keep the first or last rows, 10 unless you
say how many.

```lisp
(require lispish.frames :as f)
(define sales (f/columns :fruit #("apple" "pear" "fig") :units #(12 3 0)))
(define enough 5)

(f/column (f/where sales (> :units enough)) :fruit)
;=> #("apple")
(f/column (f/head sales 2) :fruit)
;=> #("apple" "pear")
(f/column (f/tail sales 1) :fruit)
;=> #("fig")
```

`f/distinct` drops rows that repeat an earlier one. It compares the columns you name, or every column, and keeps all of
them.

```lisp
(require lispish.frames :as f)
(define orders (f/columns :who #("ann" "bob" "ann") :qty #(1 2 3)))

(f/column (f/distinct orders :who) :qty)
;=> #(1 2)
```

## Choosing and changing columns

`f/select` keeps the columns you name, in that order, and `f/drop` removes them. `f/rename` takes old and new names in
pairs.

```lisp
(require lispish.frames :as f)
(define sales (f/columns :fruit #("apple") :units #(12) :price #(0.50M)))

(f/column-names (f/select sales :units :fruit))
;=> #(:units :fruit)
(f/column-names (f/drop sales :price))
;=> #(:fruit :units)
(f/column-names (f/rename sales :units :sold))
;=> #(:fruit :sold :price)
```

`f/with` takes names and expressions in pairs. A name that's already there is replaced. Each expression can use the
columns named before it.

```lisp
(require lispish.frames :as f)

(-> (f/columns :units #(12 3) :price #(0.50M 0.75M))
    (f/with :total (* :units :price)
            :size (if (> :total 3) "big" "small")))
```

## Sorting

`f/sort-by` takes one or more keys, smallest first. Wrap a key in `desc` for largest first. A later key decides between
rows that tie on the earlier ones.

```lisp
(require lispish.frames :as f)
(define people (f/columns :name #("cat" "ann" "bob" "dan")
                          :team #("b" "a" "b" "a")
                          :age #(30 nil 25 41)))

(f/column (f/sort-by people :team (desc :age)) :name)
;=> #("dan" "ann" "cat" "bob")
(f/column (f/sort-by people (desc :age)) :name)
;=> #("dan" "cat" "bob" "ann")
```

Rows that tie on every key stay in their original order. A missing value goes last in both directions, with `NaN` just
before it. Text is ordered by the invariant culture.

## Missing values

`f/drop-missing` removes the rows with a `nil` in the columns you name, or in any column. `f/fill-missing` takes column
names and the values to put in their place.

```lisp
(require lispish.frames :as f)
(define stock (f/columns :fruit #("apple" "pear" nil) :count #(3 nil 5)))

(f/column (f/drop-missing stock :count) :fruit)
;=> #("apple" nil)
(f/column (f/fill-missing stock :count 0) :count)
;=> #(3 0 5)
```
