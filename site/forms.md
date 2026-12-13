# Forms and evaluation

A **form** is an s-expression that is meant to be run. Running it is called **evaluating** it, and every form gives a
value: there are no statements, only expressions.

## The three rules

1. A literal, such as a number or a string, gives itself.
2. A name (a **symbol**) gives whatever it is bound to.
3. A list is a call: the first item says what to call, the rest are evaluated from left to right and passed to it.

```lisp
(define price 5)

"tea"
;=> "tea"
price
;=> 5
(* price (+ 1 1))
;=> 10
```

## Special forms

Some lists don't follow the third rule, because not everything in them should be evaluated. `if` runs only one of its
branches, and `define` does not evaluate the name it defines. These are called **special forms**, and they play the
part of C#'s keywords.

```lisp
(if (> 2 1)
    "yes"
    (System.Console:WriteLine "never runs"))
;=> "yes"
```

The ones you will meet first are `define`, `let`, `if`, `cond`, `lambda`, `do` and `quote`. [Macros](macros.md) add
more, and you can write your own.

## Everything is an expression

Because `if` gives a value, it does the job of both C#'s `if` statement and its `?:` operator. There is no `return`:
a function gives the value of its last form.

```csharp
var size = total > 100 ? "large" : "small";
```

```lisp
(define total 250)
(define size (if (> total 100) "large" "small"))
size
;=> "large"
```

`do` runs several forms in turn and gives the value of the last, like a C# block that has a result.

```lisp
(do
  (System.Console:WriteLine "working")
  (+ 1 2))
;out> working
;=> 3
```
