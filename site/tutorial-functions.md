# Tutorial: functions and decisions

A function names a calculation so you can use it again. The till needs one that prices an order.

## Define a function

`price` returns 3 for tea and 4 for anything else. `order-cost` multiplies that price by the number of cups. In
`(order-cost "tea" 2)`, `item` is `"tea"` and `cups` is 2.

```lisp
(defn price [item]
  (if (= item "tea") 3 4))

(defn order-cost [item (cups :type Integer)]
  (* cups (price item)))

(order-cost "tea" 2)
;=> 6
(order-cost "cake" 1)
;=> 4
```

`defn` takes the name, then the parameters in square brackets, then the body. There's no `return`. A function returns
the value of the last expression in its body.

`(cups :type Integer)` declares that `cups` is a whole number. Lispish then reports a call that passes something else
before the program runs. [Types](types.md) has more.

## Choose between several things

`(if test a b)` returns `a` when the test is true and `b` when it isn't. For more than two choices, use `cond`. It
takes tests and results in turn and returns the result of the first test that's true. Put `:else` last to cover
everything else.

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

A string before the body is a *docstring*. `(doc name)` prints it. It also prints `Effect: pure`, which means the
function only calculates a value.

```lisp
(defn double
  "Twice n."
  [(n :type Integer)]
  (* 2 n))

(doc double)
;out> (double (n :type Integer))
;out> Returns Integer.
;out> Effect: pure.
;out> Twice n.
```

More on [functions](functions.md), or go on to [lists](tutorial-lists.md).
