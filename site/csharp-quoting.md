# Quoting for C# developers

Quoting takes code as data instead of running it. The nearest thing in C# is an expression tree,
`Expression<Func<...>>`, which holds code as objects.

```compare csharp
Expression<Func<int>> code = () => 1 + 2;
---
(define code '(+ 1 2))
(first code)
;=> +
```

## No separate types

In Lispish the code is already a list, so the functions that work on lists work on code. [Quoting](quoting.md) shows how,
and [macros](macros.md) use it to write code.
