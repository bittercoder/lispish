# Naming for C# developers

Lispish names are lower case with hyphens, where C# uses `PascalCase` and `camelCase`. When you call .NET, keep the .NET
spelling, as in `.Message`. [Naming conventions](naming-conventions.md) lists all the shapes.

```compare csharp
bool IsAdult(int age) => age >= 18;
---
(define (adult? age) (>= age 18))
(adult? 20)
;=> true
```

## What a name says

Where C# starts a name with `Is` or `Has`, Lispish ends it in `?`. A name ending in `!` changes something that exists.

```compare csharp
var count = 0;
count++;
---
(define count-of (atom 0))
(swap! count-of inc)
;=> 1
```

C# marks an async method with an `Async` suffix. Lispish uses `-async` for forms that define or are something that
awaits, such as `define-async`.
