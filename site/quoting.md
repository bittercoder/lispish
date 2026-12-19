# Quoting: code as data

Code in Lisp is written as lists, and lists are also ordinary data. That is the idea that sets Lisp apart from C#,
and [macros](macros.md) are built on it.

## quote

Normally a list is a call. A `'` in front says to take it as it is written instead. `'x` is short for `(quote x)`.

```lisp
(+ 1 2)
;=> 3
'(+ 1 2)
;=> (+ 1 2)
(quote (+ 1 2))
;=> (+ 1 2)
```

The second gives a list of three items: the symbol `+`, and the numbers 1 and 2. You can take it apart like any list.

```lisp
(define code '(+ 1 2))

(first code)
;=> +
(rest code)
;=> (1 2)
```

The nearest thing in C# is an expression tree, `Expression<Func<...>>`, which holds code as objects. In Lisp no
separate types are needed, as the code already is a list.

## Quoting names

Quoting a name gives the **symbol** itself, not what it is bound to.

```lisp
(define answer 42)

answer
;=> 42
'answer
;=> answer
```

## Quoting data

Quoting is also a short way to write a list of constants. Nothing inside is evaluated, so use `list` when the items
are to be worked out.

```lisp
'(1 (+ 1 1) 3)
;=> (1 (+ 1 1) 3)
(list 1 (+ 1 1) 3)
;=> (1 2 3)
```

The same goes for a vector, a map or a set, whose items are evaluated unless it is quoted:

```lisp
#(1 (+ 1 1))
;=> #(1 2)
'#(1 (+ 1 1))
;=> #(1 (+ 1 1))
'{:total (+ 1 2)}
;=> {:total (+ 1 2)}
```

## Templates

A backquote, `` ` ``, quotes like `'` but lets you fill in parts: `,x` puts in the value of `x`. Macros use this to
write code.

```lisp
(define name "Ada")

`(hello ,name)
;=> (hello "Ada")
```

See [templates](templates.md) for more.
