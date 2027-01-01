# Tutorial: values and names

This tutorial builds a small till for a tea shop. You can edit and run each example here, or type it into your
[REPL](tutorial-repl.md).

## Numbers and text

Lispish writes the operator first, inside the parentheses. `(+ 3 3 2)` adds the price of three items. `+` and `*`
take any number of values.

`str` joins values into a string. Here the inner `(* 3 4)` is evaluated first, and `str` joins its result to the text.

```lisp
(+ 3 3 2)
;=> 8
(str "Total: " (* 3 4))
;=> "Total: 12"
```

## Naming things

`def` gives a value a name that the rest of the program can use.

`let` makes names that last only until its closing parenthesis. The names go in square brackets, each followed by its
value. The code after the brackets is the *body*. Here `cups` is 2, `cost` is `cups` times `tea-price`, and the body
builds a sentence from them.

```lisp
(def tea-price 3)

(let [cups 2
      cost (* cups tea-price)]
  (str cups " cups cost " cost))
;=> "2 cups cost 6"
```

## An order

An order has an item and a number of cups. A *map* holds such values together, each under a *key*. A name that starts
with `:` is a *keyword*, and keywords make good keys. `(get order :item)` returns the value under `:item`.

```lisp
(def order {:item "tea" :cups 2})

(get order :item)
;=> "tea"
(get order :cups)
;=> 2
```

Try adding a `:size` key and reading it back. More on [values](values.md), or go on to
[functions and decisions](tutorial-functions.md).
