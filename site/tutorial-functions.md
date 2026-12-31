# Tutorial: functions and decisions

A function names a calculation so you can use it again. The till needs one that prices an order.

## Define a function

```lisp
(defn price [item]
  (if (= item "tea") 3 4))

(defn order-cost [item cups]
  (* cups (price item)))

(order-cost "tea" 2)
;=> 6
(order-cost "cake" 1)
;=> 4
```

`defn` takes the name, then the parameters in square brackets, then the body. There's no `return`. A function returns
the value of its last form.

## Choose between several things

`if` picks between two. `cond` takes tests and results in turn, and `:else` catches the rest.

```lisp
(defn price [item]
  (cond
    (= item "tea") 3
    (= item "coffee") 4
    :else 5))

(price "coffee")
;=> 4
(price "cake")
;=> 5
```

## Say what it does

A string before the body is a *docstring*. `(doc name)` prints it.

```lisp
(defn double
  "Twice n."
  [n]
  (* 2 n))

(doc double)
;out> (double n)
;out> Effect: pure.
;out> Twice n.
```

More on [functions](functions.md), or go on to [lists](tutorial-lists.md).
