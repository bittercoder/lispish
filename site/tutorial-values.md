# Tutorial: values and names

This tutorial builds a small till for a tea shop. You can edit and run each example here, or type it into your
[REPL](tutorial-repl.md).

## Numbers and text

`+` and `*` take any number of arguments. `str` joins values into a string.

```lisp
(+ 3 3 2)
;=> 8
(str "Total: " (* 3 4))
;=> "Total: 12"
```

## Naming things

`def` gives a value a name. `let` makes names that only last as long as its body. They go in square brackets, each
with its value.

```lisp
(def tea-price 3)

(let [cups 2
      cost (* cups tea-price)]
  (str cups " cups cost " cost))
;=> "2 cups cost 6"
```

## An order

A *map* holds values under keys. A key that starts with `:` is a *keyword*. `get` looks a key up.

```lisp
(def order {:item "tea" :cups 2})

(get order :item)
;=> "tea"
(get order :cups)
;=> 2
```

Try adding a `:size` key and reading it back. More on [values](values.md), or go on to
[functions and decisions](tutorial-functions.md).
