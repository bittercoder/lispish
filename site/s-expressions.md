# S-expressions

Lisp has one piece of syntax to learn: the **s-expression**. It is either a single value, such as `42`, `"tea"` or a
name, or a list of s-expressions in parentheses, separated by spaces.

Where C# has a different syntax for calls, operators, `if`, `var` and declarations, Lisp writes them all as lists,
with the thing to do first:

```csharp
Math.Max(3, 7)
1 + 2 + 3
name.ToUpper()
```

```lisp
(System.Math:Max 3 7)
;=> 7
(+ 1 2 3)
;=> 6
(.ToUpper "ada")
;=> "ADA"
```

A static member is written with a colon, `System.Math:Max`. A dot works too, `System.Math.Max`, as it does in C#, but it is
less precise: see [Calling .NET](dotnet.md#members).

## Reading a call

Read `(f a b)` as `f(a, b)`: the opening parenthesis moves in front of the function name, and the commas go.

Operators are functions like any other, so `+` comes first too, and takes as many arguments as you give it. There is
no operator precedence to remember, since the parentheses already say what happens first.

```csharp
(2 + 3) * 4
2 + 3 * 4
```

```lisp
(* (+ 2 3) 4)
;=> 20
(+ 2 (* 3 4))
;=> 14
```

## Nesting

An argument can be another list. Read from the inside out, as you would in C#. When a line gets long, break it and
indent, so that arguments line up. Nobody counts closing parentheses: the indentation shows the shape, and editors
match them for you.

```lisp
(System.Math:Max
  (+ 10 5)
  (* 2 6))
;=> 15
```

## Names

Without operators built into the syntax, names can use almost any character. `-`, `?`, `!`, `*` and `>` are all
common, so `add-tax`, `empty?` and `->` are each one name. By convention words are joined with `-`, a test ends in `?`,
and something that changes a value ends in `!`.

This is why spaces matter: `(- a b)` subtracts, while `a-b` is a name.

```lisp
(define a 10)
(define b 3)
(define a-b 100)

(- a b)
;=> 7
a-b
;=> 100
```
