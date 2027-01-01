# Coming from another language

What you know from C#, Clojure or another Lisp mostly carries over. The biggest change from C# is that the function comes
first, inside the parentheses.

```compare csharp
var total = price * 3;
---
(def total (* price 3))
```

## C#

If you write C#, read [S-expressions](csharp-s-expressions.md), [forms and evaluation](csharp-forms.md),
[defining names](csharp-names.md) and [functions](csharp-functions.md) in that order. Then
[types](csharp-types.md) shows how what you know about C# types carries over. Read
[naming conventions](csharp-naming-conventions.md) and [quoting](csharp-quoting.md) when you need them.
[Lispish and .NET](dotnet-overview.md) shows how to use the libraries you already know.

## Clojure

[Lispish for Clojure developers](clojure.md) covers what differs when you write code. Then see
[types](clojure-types.md), [collections](clojure-data.md) and [.NET, state and concurrency](clojure-dotnet.md).
