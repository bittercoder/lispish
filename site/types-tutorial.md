# Tutorial: from no types to strict mode

A program that works out the price of an order at a tea stall can go wrong in small ways: a number of cups that arrives
as text, or a misspelled key. In this tutorial you add types to such a program a step at a time, and see which mistakes
each step catches. At the end you turn on [strict mode](strict-mode.md), which also reports code whose types Lispish
can't work out. Strict mode is on by default, so the first steps turn it off.

## Start without types

An order is a dictionary, and this first version has no types. The line `(language :types :loose)` turns strict mode
off, so that it doesn't ask for them yet.

```lisp
(language :types :loose)   ; no types yet
(defn cost [order]
  (* (:price order) (:cups order)))

(cost {:price 2.50M :cups 2})
;=> 5.00M
```

Nothing says what an order holds. If `:cups` is a string, the program only notices at `*`. The error is about the
multiplication inside the function, and doesn't mention the order.

```lisp
(language :types :loose)   ; no types yet
(defn cost [order]
  (* (:price order) (:cups order)))

(cost {:price 2.50M :cups "2"})
;error> *: expected a Number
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

From here on, an order names a drink and a size, and the price depends on the size. A size is one of two keywords, so list them with [`defenum`](value-sets.md). The order is a dictionary with three keys,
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
;error> the type of order does not allow the key :sise
```

Your editor completes the keys of an `Order` and the values of a `Size` as you write them. It also underlines the misspelled key before you run anything.

`lispish check` reports the same mistakes without running the program. Save the definitions in `stall.lsp`, add
`(cost {:drink "tea" :size :huge :cups 2})` at the end, and run:

```sh
lispish check stall.lsp
```

It points at `:huge` and says that `:size` takes `:small` or `:large`.

## Check what arrives from outside

A value read from a file or a web request could be anything, so check it when it arrives.
[`matches?`](checking-values.md) returns `true` if the value fits a type. `explain` lists what's wrong with it. `expect`
returns the value if it fits, and throws if it doesn't.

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

Check such a value once, where it arrives. After that, you can pass it to functions that take an `Order`.

## Turn on strict mode

So far, when Lispish can't work out a type, it says nothing. Delete the `(language :types :loose)` line, and
`lispish check` and your editor report it. The program runs the same way as before.

You can also list these reports from inside a program, with `strict-check`. In this version, the parameter of `cost` has
no type:

```lisp
(defn cost [order] :returns Decimal
  (* 2.50M (:cups order)))

(:message (first (strict-check)))
;=> "the type of (:cups order) is unknown until it runs, as nothing says what :cups of order holds"
```

This is the finished program. Strict mode has nothing to report.

```lisp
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
