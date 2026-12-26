# S-expressions for C# developers

Lispish writes calls, operators and declarations as lists, with the thing to do first. Read `(f a b)` as `f(a, b)`: the
opening parenthesis moves in front of the function name, and the commas go. [S-expressions](s-expressions.md) has the
full rules.

```compare csharp
Math.Max(3, 7)
---
(System.Math:Max 3 7)
;=> 7
===
"ada".ToUpper()
---
(.ToUpper "ada")
;=> "ADA"
```

`System.Math:Max` is a static member and `.ToUpper` is an instance member. [Calling .NET](dotnet.md#members) explains
both.

## Operators

Operators are functions, so `+` comes first too and takes as many arguments as you give it. There's no operator
precedence to remember, because the parentheses say what happens first.

```compare csharp
1 + 2 + 3
---
(+ 1 2 3)
;=> 6
===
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

## Names

A name can use characters that are operators in C#, such as `-`, `?`, `!`, `*` and `>`. This is why spaces matter:
`(- a b)` subtracts, while `a-b` is one name.
