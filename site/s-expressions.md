# S-expressions

Lisp code is written as **s-expressions**. An s-expression is either a single value, such as `42`, `"tea"` or a name, or
a list of s-expressions in parentheses, separated by spaces.

Calls, operators, `if` and declarations are all written as lists, with the thing to do first:

```compare csharp
Math.Max(3, 7)
---
(System.Math:Max 3 7)
;=> 7
===
1 + 2 + 3
---
(+ 1 2 3)
;=> 6
===
"ada".ToUpper()
---
(.ToUpper "ada")
;=> "ADA"
```

`System.Math:Max` is a static member and `.ToUpper` is an instance member. [Calling .NET](dotnet.md#members) explains
both.

## Reading a call

Read `(f a b)` as `f(a, b)`. The opening parenthesis moves in front of the function name, and the commas go.

Operators are functions, so `+` comes first too and takes as many arguments as you give it. There's no operator
precedence to remember, because the parentheses say what happens first.

```compare csharp
(2 + 3) * 4
---
(* (+ 2 3) 4)
;=> 20
===
2 + 3 * 4
---
(+ 2 (* 3 4))
;=> 14
```

## Nesting

An argument can be another list. Read from the inside out, as you would in C#.

When a line gets long, break it and indent so that the arguments line up. The indentation shows the shape, and your
editor can match the parentheses for you.

```lisp
(System.Math:Max
  (+ 10 5)
  (* 2 6))
;=> 15
```

## Names

A name can use characters that are operators in C#, such as `-`, `?`, `!`, `*` and `>`. `add-tax`, `empty?` and `->`
are each one name. [Naming conventions](naming-conventions.md) says what they mean.

This is why spaces matter. `(- a b)` subtracts, while `a-b` is a name.

```lisp
(define a 10)
(define b 3)
(define a-b 100)

(- a b)
;=> 7
a-b
;=> 100
```
