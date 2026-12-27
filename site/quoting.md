# Quoting: code as data

Lisp code is written as lists, and lists are also ordinary data. **Quoting** takes a piece of code as data instead of
running it. [Macros](macros.md) are built on this.

## quote

A `'` in front of a list returns the list as it's written, without calling anything. `'x` is short for `(quote x)`.

```lisp
(+ 1 2)
;=> 3
'(+ 1 2)
;=> (+ 1 2)
(quote (+ 1 2))
;=> (+ 1 2)
```

The quoted form is a list of three items: the symbol `+`, and the numbers 1 and 2. You can take it apart like any list.

```lisp
(def code '(+ 1 2))

(first code)
;=> +
(rest code)
;=> (1 2)
```

## Quoting names

A quoted name is the **symbol** itself, not the value bound to it.

```lisp
(def answer 42)

answer
;=> 42
'answer
;=> answer
```

## Quoting data

Quoting is also a short way to write a list of constants. Nothing inside is evaluated, so use `list` when you want the
items evaluated.

```lisp
'(1 (+ 1 1) 3)
;=> (1 (+ 1 1) 3)
(list 1 (+ 1 1) 3)
;=> (1 2 3)
```

The items of a vector, map or set are evaluated unless you quote it.

```lisp
[1 (+ 1 1)]
;=> [1 2]
'[1 (+ 1 1)]
;=> [1 (+ 1 1)]
'{:total (+ 1 2)}
;=> {:total (+ 1 2)}
```

## Templates

A backquote, `` ` ``, quotes like `'` but lets you fill in parts. `~x` puts in the value of `x`.

```lisp
(def name "Ada")

`(hello ~name)
;=> (hello "Ada")
```

Macros use this to write code. See [Templates](templates.md). A comma doesn't unquote. It's
[whitespace](s-expressions.md#commas).
