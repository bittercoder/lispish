# Forms and evaluation

A **form** is an s-expression that's meant to be run. Running it is called **evaluating** it. Every form returns a
value: there are no statements, only expressions.

## The three rules

1. A literal, such as a number or a string, is its own value.
2. A name (a **symbol**) is the value bound to it.
3. A list is a call. The first item is the function, and the rest are evaluated from left to right and passed to it.

```lisp
(define price 5)

"tea"
;=> "tea"
price
;=> 5
(* price (+ 1 1))
;=> 10
```

The first item is evaluated too, so it can be a form that returns a function.

```lisp
((if true + -) 10 3)
;=> 13
```

## Special forms

A **special form** is a list that doesn't follow the third rule, because not all of it is evaluated. `if` evaluates
only one of its branches, and `define` doesn't evaluate the name it defines. They play the part of C#'s keywords.

```lisp
(if (> 2 1)
    "yes"
    (System.Console:WriteLine "never runs"))
;=> "yes"
```

The ones you'll meet first are `define`, `let`, `if`, `cond`, `lambda`, `do` and `quote`. You can add forms of your own
with [macros](macros.md).

## Everything is an expression

`if` returns a value, so it does the job of both C#'s `if` statement and its `?:` operator. There's no `return`: a
function returns the value of its last form.

```compare csharp
var total = 250;
var size = total > 100 ? "large" : "small";
---
(define total 250)
(define size (if (> total 100) "large" "small"))
size
;=> "large"
```

`do` runs several forms in turn and returns the value of the last one.

```lisp
(do
  (System.Console:WriteLine "working")
  (+ 1 2))
;out> working
;=> 3
```
