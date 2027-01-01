# Tutorial: working with lists

A till takes many orders, and you want to work on them together. A list holds values one after another.

## Make a list

`(list 6 4 8)` makes a list of three order costs. `count` returns how many items it has, and `first` returns the first.

```lisp
(def costs (list 6 4 8))

(count costs)
;=> 3
(first costs)
;=> 6
```

## Work on every item

`fn` makes a function without a name. `(fn [cost] (* 2 cost))` takes a `cost` and returns twice as much.

`map` calls a function with each item and returns the results. `filter` returns the items for which the function returns
`true`.

```lisp
(def costs (list 6 4 8))

(map (fn [cost] (* 2 cost)) costs)
;=> (12 8 16)
(filter (fn [cost] (> cost 5)) costs)
;=> (6 8)
```

## Add them up

`(reduce + 0 costs)` adds the items one at a time, starting from 0.

To total only the orders over 5, filter first and then add. `->>` lets you write the steps in the order they happen. It
passes `costs` to `filter` as its last argument, and passes that result to `reduce` as its last argument.

```lisp
(def costs (list 6 4 8))

(->> costs
     (filter (fn [cost] (> cost 5)))
     (reduce + 0))
;=> 14
```

More on [sequences](sequences.md) and [pipelines](pipelines.md), or go on to
[writing a program](tutorial-program.md).
