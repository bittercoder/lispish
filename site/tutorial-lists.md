# Tutorial: working with lists

A till takes many orders. A list holds them in order.

## Make a list

```lisp
(define costs (list 6 4 8))

(count costs)
;=> 3
(first costs)
;=> 6
```

## Work on every item

`map` calls a function with each item. `filter` keeps the items a test is true for. `lambda` makes a function without a
name.

```lisp
(define costs (list 6 4 8))

(map (lambda (cost) (* 2 cost)) costs)
;=> (12 8 16)
(filter (lambda (cost) (> cost 5)) costs)
;=> (6 8)
```

## Add them up

`reduce` combines the items one at a time, starting from a value. `->>` passes each result on as the last argument of the
next step, so you read the steps in order.

```lisp
(define costs (list 6 4 8))

(->> costs
     (filter (lambda (cost) (> cost 5)))
     (reduce + 0))
;=> 14
```

More on [sequences](sequences.md) and [pipelines](pipelines.md), or go on to
[writing a program](tutorial-program.md).
