# Coming from another language

What you know from C#, Clojure or another Lisp mostly carries over. The biggest change from C# is that the function comes
first, inside the parentheses.

```compare csharp
var total = price * 3;
---
(def total (* price 3))
```

## C#

Start with [S-expressions](csharp-s-expressions.md), then [forms](csharp-forms.md), [names](csharp-names.md) and
[functions](csharp-functions.md). [Types](csharp-types.md) shows how your C# type knowledge carries over. [Lispish and .NET](dotnet-overview.md) shows how to use the libraries you already
know.

## Clojure

[Lispish for Clojure developers](clojure.md) covers what differs when you write code. Then see
[types](clojure-types.md), [collections](clojure-data.md) and [.NET, state and concurrency](clojure-dotnet.md).
