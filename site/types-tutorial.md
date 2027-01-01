# Tutorial: from no types to strict mode

In this tutorial you take a short program with no types and add them a step at a time, until
[strict mode](strict-mode.md) accepts it. The program works out what an order at a tea stall costs.

## Start without types

An order is a dictionary. The program runs as it is.

```lisp
(defn cost [order]
  (* (:price order) (:cups order)))

(cost {:price 2.50M :cups 2})
;=> 5.00M
```

Nothing says what an order holds, so a wrong value gets as far as `*`. The error is about the multiplication, inside the
function, and not about the order.

```lisp
(defn cost [order]
  (* (:price order) (:cups order)))

(cost {:price 2.50M :cups "2"})
;error> *: not a number
```

## Type the parameters and the result

Write `(name :type T)` for a parameter and `:returns T` for the result. `(Integer :min 1)` is a whole number that is 1 or
more.

```lisp
(defn cost [(price :type Decimal) (cups :type (Integer :min 1))] :returns Decimal
  (* price cups))

(cost 2.50M 2)
;=> 5.00M
(cost 2.50M 0)
;error> cups must be (Integer :min 1), but was given 0, an Integer
```

The wrong value is now reported at the call, with the name of the parameter.

## Name your own types

A size is one of two keywords, so list them with [`defenum`](value-sets.md). The order is a dictionary with three keys,
so describe it with [`deftype`](shapes.md).

```lisp
(defenum Size :small :large)

(deftype Order {:drink String :size Size :cups (Integer :min 1)})

(defn price [(size :type Size)] :returns Decimal
  (match size :small 2.50M :large 3.50M))

(defn cost [(order :type Order)] :returns Decimal
  (* (price (:size order)) (:cups order)))

(cost {:drink "tea" :size :large :cups 2})
;=> 7.00M
(cost {:drink "tea" :sise :large :cups 2})
;error> order has no key :sise
```

Your editor completes the keys of an `Order` and the values of a `Size` as you write them. It also underlines the
misspelt key before you run anything.

`lispish check` reports the same mistakes without running the program. Save the definitions in `stall.lsp`, add
`(cost {:drink "tea" :size :huge :cups 2})` at the end, and run:

```sh
lispish check stall.lsp
```

It points at `:huge` and says that `:size` takes `:small` or `:large`.

## Check what arrives from outside

A value read from a file or a request has no declared type. [`matches?`](checking-values.md) tests it, `explain` lists
what is wrong with it, and `expect` returns it or throws.

```lisp
(deftype Order {:drink String :cups (Integer :min 1)})

(def received {:drink "tea" :cups "2"})

(matches? Order received)
;=> false
(:at (first (explain Order received)))
;=> [:cups]
(expect Order received)
;error> expect: key :cups of the value must be (Integer :min 1), but is "2", a String
```

Check such a value once, where it arrives. The functions that take an `Order` can then rely on it.

## Turn on strict mode

So far Lispish says nothing about code whose types it can't tell. Add `(language :types :strict)` at the top of the file, and
`lispish check` and your editor report it. The program runs as it did before.

`strict-check` lists the same findings from inside a program. Here `cost` has lost the type of its parameter:

```lisp
(language :types :strict)

(defn cost [order] :returns Decimal
  (* 2.50M (:cups order)))

(:message (first (strict-check)))
;=> "the type of (:cups order) is unknown until it runs"
```

This is the finished program. Strict mode has nothing to report.

```lisp
(language :types :strict)

(defenum Size :small :large)

(deftype Order {:drink String :size Size :cups (Integer :min 1)})

(defn price [(size :type Size)] :returns Decimal
  (match size :small 2.50M :large 3.50M))

(defn cost [(order :type Order)] :returns Decimal
  (* (price (:size order)) (:cups order)))

(def received {:drink "tea" :size :large :cups 2})

(cost (expect Order received))
;=> 7.00M
(strict-check)
;=> ()
```

Add `:medium` to `Size` and `lispish check` reports that the `match` in `price` misses it.

Next, [types on parameters](typed-parameters.md) and [the list of types](type-names.md) cover what you can write. The
**Types** examples in the [Playground](playground.md) each try one feature.
