# Coming from another language

What you know from C#, Clojure or Common Lisp mostly carries over. The biggest change from C# is that the function comes
first, inside the parentheses.

```compare csharp
var total = price * 3;
---
(def total (* price 3))
```

## C#

Start with [S-expressions](csharp-s-expressions.md), then [forms](csharp-forms.md), [names](csharp-names.md) and
[functions](csharp-functions.md). [Lispish and .NET](dotnet-overview.md) shows how to use the libraries you already
know.

## Clojure

[Lispish for Clojure developers](clojure.md) covers what differs when you write code. Then see
[collections](clojure-data.md) and [.NET, state and concurrency](clojure-dotnet.md).

## Common Lisp

[Lispish for Common Lisp developers](common-lisp.md) lists the differences. The
[`lispish.common-lisp` module](common-lisp-module.md) adds Common Lisp names.
