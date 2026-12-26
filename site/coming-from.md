# Coming from another language

What you know from C#, Clojure or Common Lisp mostly carries over. The biggest change from C# is that the function comes
first, inside the parentheses.

```compare csharp
var total = price * 3;
---
(define total (* price 3))
```

## C#

Start with [S-expressions](csharp-s-expressions.md), then [forms](csharp-forms.md), [names](csharp-names.md) and
[functions](csharp-functions.md). [Lispish and .NET](dotnet-overview.md) shows how to use the libraries you already
know.

## Clojure

[Lispish for Clojure developers](clojure.md) lists the differences in syntax. Further pages cover
[data](clojure-data.md), [abstractions](clojure-abstractions.md) and [.NET and concurrency](clojure-dotnet.md).

## Common Lisp

[Lispish for Common Lisp developers](common-lisp.md) lists the differences. The
[`lispish.common-lisp` module](common-lisp-module.md) adds Common Lisp names.
